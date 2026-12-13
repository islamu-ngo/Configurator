using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core;

namespace Configurator.Cli.Rendering.Machine;

internal static class CliMachineOutput
{
    internal static byte[] Serialize(CliReceiptContext command, CliCommandResult result, int maximumOutputBytes)
    {
        CliMachineDiagnostic[] diagnostics = result.Diagnostics.Select(CliDiagnostics.Sanitize).ToArray();
        string digest = DetailDigest(command, result, diagnostics);
        CliMachineDetail? detail = HasDetailFailure(result) ? null : Detail(command, result, diagnostics, digest);
        CliMachineDiagnostic[] inline = diagnostics.OrderByDescending(IsOperational).Take(16).ToArray();
        int inlineBudget = detail is null ? 8192 : 4096;
        while (inline.Sum(DiagnosticBytes) > inlineBudget) inline = inline[..^1];
        int budget = 8192 - inline.Sum(DiagnosticBytes);
        if (detail is not null)
        {
            detail = FitDetail(detail, budget);
            if (!detail.Terminal && detail.ReturnedCount == 0) throw new IOException("detail-item-unencodable");
        }
        CliMachineEnvelope envelope = CreateEnvelope(command, result, inline, diagnostics.Length, digest, detail);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(envelope, CliJsonContext.Default.CliMachineEnvelope);
        if (body.Length + 1 > maximumOutputBytes) throw new IOException("output-bound");
        byte[] framed = new byte[body.Length + 1];
        body.CopyTo(framed, 0);
        framed[^1] = (byte)'\n';
        return framed;
    }

    private static CliMachineInvocation ResolveInvocation(CliReceiptContext command)
    {
        string family = CliCommandRegistry.Families.Any(item => item.Name == command.Family) ? command.Family : "cli";
        if (CliCommandRegistry.IsSingleOperationRootFamily(family) && command.Operation != family) family = "cli";
        string operation = family == "cli" && command.Operation == "version"
            ? "version"
            : CliCommandRegistry.TryResolve(family: family, operation: command.Operation, out _) ? command.Operation : "help";
        return new(CommandFamily: family, Operation: operation, Mode: "machine");
    }

    private static CliMachineEnvelope CreateEnvelope(CliReceiptContext command, CliCommandResult result,
        CliMachineDiagnostic[] inline, int diagnosticCount, string digest, CliMachineDetail? detail)
    {
        CliMachineInvocation invocation = ResolveInvocation(command);
        string category = CliResults.Lower(result.Exit);
        var envelope = new CliMachineEnvelope(CliCommandSchemaMetadata.EnvelopeVersion,
            invocation, status: category, exitCategory: category, (int)result.Exit, command.DryRun,
            inline, invocation.CommandFamily == "secret" ? result.Artifacts.Select(artifact => artifact with { Digest = null }) : result.Artifacts,
            result.Coverage with { DetailDigest = digest }, result.Readiness)
        {
            Completion = result.Assessment is not null ? result.Completion
                : result.Completion == "cancelled" ? "cancelled" : result.Exit == CliExitCode.Success ? "completed" : "failed",
            Preparation = result.Preparation,
            Cleanup = result.Cleanup,
            DiagnosticsTotal = diagnosticCount,
            DiagnosticsOmitted = diagnosticCount - inline.Length,
            DetailDigest = digest,
            Detail = detail,
            Assessment = result.Assessment,
            Workflow = result.Workflow,
            LocalOrigin = result.LocalOrigin,
            Help = result.Help
        };
        return result.Help is null ? AttachContent(envelope, result) : envelope;
    }

    private static CliMachineEnvelope AttachContent(CliMachineEnvelope envelope, CliCommandResult result)
    {
        string family = envelope.Invocation.CommandFamily;
        string operation = envelope.Invocation.Operation;
        if (family is "info" or "doctor" || family == "cli" && operation == "version")
            return envelope with { Info = result.Info };
        if (family == "definition")
            return AttachDefinition(envelope, result);
        if (family != "schema" || result.Exit != CliExitCode.Success) return envelope;
        return operation switch
        {
            "export" => envelope with { Schema = result.Schema },
            "list" => envelope with { SchemaCatalog = result.SchemaCatalog },
            _ => envelope
        };
    }

    private static CliMachineEnvelope AttachDefinition(CliMachineEnvelope envelope, CliCommandResult result) =>
        envelope.Invocation.Operation switch
        {
            "test" => envelope with { FixtureReport = result.FixtureReport },
            "init" => envelope with { EnvSchemaReport = result.EnvSchemaReport },
            "describe" when result.Exit == CliExitCode.Success => envelope with { DefinitionDescription = result.DefinitionDescription },
            "diff" when result.Exit == CliExitCode.Success => envelope with { RevisionDiff = result.RevisionDiff },
            "check" or "build" or "lint" when result.Exit == CliExitCode.Success && result.LocalOrigin is null =>
                envelope with { AuthoringContractVersion = ConfiguratorVersion.Current, RuntimeSchemaVersion = ConfiguratorVersion.Current },
            _ => envelope
        };

    private static int DiagnosticBytes(CliMachineDiagnostic diagnostic) =>
        JsonSerializer.SerializeToUtf8Bytes(diagnostic, CliJsonContext.Default.CliMachineDiagnostic).Length;

    private static bool IsOperational(CliMachineDiagnostic diagnostic) => diagnostic.Code is
        "io-failed" or "internal-failed" or "publication-failed" or "publication-cleanup-failed" or "publication-status-invalid"
        or "cancelled" or "detail-digest-mismatch";

    internal static CliCommandResult ValidateDetail(CliReceiptContext command, CliCommandResult result)
    {
        if (command.Detail is null) return result;
        if (command.Detail == "findings" && result.Assessment is null)
            return command.Operation == "compare" && result.Exit != CliExitCode.Success ? result
                : CliResults.Failure(CliExitCode.Usage, code: "detail-kind-unavailable", path: "/detail");
        CliMachineDiagnostic[] diagnostics = result.Diagnostics.Select(CliDiagnostics.Sanitize).ToArray();
        string digest = DetailDigest(command, result, diagnostics);
        if ((command.Offset > 0 || command.ExpectedDetailDigest is not null) && command.ExpectedDetailDigest != digest)
            return CliResults.Failure(CliExitCode.Data, code: "detail-digest-mismatch", path: "/detail");
        return ValidatePage(command, result, diagnostics, digest);
    }

    private static CliCommandResult ValidatePage(CliReceiptContext command, CliCommandResult result,
        CliMachineDiagnostic[] diagnostics, string digest)
    {
        CliMachineDetail detail = Detail(command, result, diagnostics, digest)!;
        if (detail.RetainedCount is < 0 or > 4096 || command.Offset > detail.RetainedCount)
            return CliResults.Failure(CliExitCode.Data, code: "detail-offset-invalid", path: "/detail");
        // Reserve the same inline budget as Serialize; all legal pages must make progress.
        int inlineBytes = diagnostics.OrderByDescending(IsOperational).Take(16).Sum(DiagnosticBytes);
        CliMachineDetail fitted = FitDetail(detail, 8192 - Math.Min(val1: 4096, val2: inlineBytes));
        return !fitted.Terminal && fitted.ReturnedCount == 0
            ? CliResults.Failure(CliExitCode.Data, code: "detail-item-unencodable", path: "/detail") : result;
    }

    private static bool HasDetailFailure(CliCommandResult result) =>
        result.Diagnostics.Any(item => item.Code.StartsWith("detail-", StringComparison.Ordinal));

    private static CliMachineDetail FitDetail(CliMachineDetail detail, int budget)
    {
        while (JsonSerializer.SerializeToUtf8Bytes(detail, CliJsonContext.Default.CliMachineDetail).Length > budget
            && detail.ReturnedCount > 0)
            detail = detail.Findings.Count > 0 ? detail with { Findings = detail.Findings.SkipLast(1).ToArray() }
                : detail.Diagnostics.Count > 0 ? detail with { Diagnostics = detail.Diagnostics.SkipLast(1).ToArray() }
                : detail with { Coverage = detail.Coverage.SkipLast(1).ToArray() };
        return detail;
    }

    private static CliMachineDetail? Detail(CliReceiptContext command, CliCommandResult result,
        CliMachineDiagnostic[] diagnostics, string digest)
    {
        if (command.Detail is null) return null;
        CliMachineDetail Page(int retained, int? total) => new()
        {
            Kind = command.Detail,
            Offset = command.Offset,
            Limit = command.Limit,
            RetainedCount = retained,
            Total = total,
            Digest = digest
        };
        if (command.Detail == "findings")
            return result.Assessment is { } assessment
                ? Page(assessment.RetainedCount, assessment.Total) with
                {
                    Findings = assessment.Findings.Skip(command.Offset).Take(command.Limit).ToArray()
                }
                : null;
        if (command.Detail == "diagnostics")
            return Page(diagnostics.Length, diagnostics.Length) with
            {
                Diagnostics = diagnostics.Skip(command.Offset).Take(command.Limit).ToArray()
            };
        CliMachineCoverageEntry[] entries = result.Coverage.CoveredKeys.Select(id => new CliMachineCoverageEntry(Id: id, State: "covered"))
            .Concat(result.Coverage.MissingKeys.Select(id => new CliMachineCoverageEntry(Id: id, State: "missing")))
            .OrderBy(item => item.Id, StringComparer.Ordinal).ThenBy(item => item.State, StringComparer.Ordinal).ToArray();
        return Page(entries.Length, entries.Length) with
        {
            Coverage = entries.Skip(command.Offset).Take(command.Limit).ToArray()
        };
    }

    private static string DetailDigest(CliReceiptContext command, CliCommandResult result, CliMachineDiagnostic[] diagnostics)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Add(result.DefinitionDigest ?? "unassessed"); Add(command.Family); Add(command.Operation);
        foreach (string id in command.Artifacts.Order(StringComparer.Ordinal)) Add(id);
        Action<string> add = Add;
        foreach (CliMachineDiagnostic diagnostic in diagnostics) AddDiagnostic(diagnostic, add);
        foreach (string key in result.Coverage.CoveredKeys) { Add("covered"); Add(key); }
        foreach (string key in result.Coverage.MissingKeys) { Add("missing"); Add(key); }
        Add(result.Readiness.State);
        if (result.Assessment is { } assessment)
        {
            Add(JsonSerializer.Serialize(assessment, CliJsonContext.Default.CliMachineAssessment));
            foreach (CliMachineFinding finding in assessment.Findings)
                Add(JsonSerializer.Serialize(finding, CliJsonContext.Default.CliMachineFinding));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
        void Add(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(bytes); hash.AppendData([0]);
        }
    }

    private static void AddDiagnostic(CliMachineDiagnostic diagnostic, Action<string> add)
    {
        add(diagnostic.Code); add(diagnostic.Path); add(diagnostic.Severity);
        add(Position(diagnostic.Line));
        add(Position(diagnostic.Column));
        add(Position(diagnostic.ByteOffset));
        add(diagnostic.Source is null ? "" : JsonSerializer.Serialize(diagnostic.Source, CliJsonContext.Default.CliMachineSourceLocation));
        add(diagnostic.Correction is null ? "" : JsonSerializer.Serialize(diagnostic.Correction, CliJsonContext.Default.CliMachineCorrectionLocation));
        add(diagnostic.ConstraintId ?? "");
        IReadOnlyList<CliMachineCorrectionLocation> targets = diagnostic.Targets ?? [];
        add(targets.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (CliMachineCorrectionLocation target in targets)
            add(JsonSerializer.Serialize(target, CliJsonContext.Default.CliMachineCorrectionLocation));
    }

    private static string Position(long? position) =>
        position?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
}
