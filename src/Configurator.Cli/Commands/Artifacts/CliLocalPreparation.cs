namespace Configurator.Cli;

using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Presentation;

internal static class CliLocalPreparation
{
    private static readonly FrozenSet<string> Supported = DefinitionProfile.Capabilities.ToFrozenSet(StringComparer.Ordinal);

    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken token)
    {
        string? path = command.Source ?? command.Definition;
        if (string.IsNullOrEmpty(path) || path == "-" || command.Root is not null || command.Against is not null ||
            command.Tag is not null || command.Answers is not null || command.ExpectedDetailDigest is not null ||
            command.Format is not (null or "dotenv"))
            return CliResults.Failure(CliExitCode.Usage, "local-input-selection");
        var dialect = command.EnvironmentDialect == "compose" ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun;
        using var slot = new EnvSchemaWorkspaceAdmission();
        EnvSchemaWorkspaceOutcome outcome;
        using (var buffer = await CliIoOperations.ReadAsync(invocation, path, token))
            outcome = slot.Open(buffer.Bytes, dialect, DefinitionSessionPrivacy.NativeComplete, Supported, token);
        if (outcome is EnvSchemaWorkspaceOutcome.Refused refused)
            return CliResults.Failure(CliExitCode.Data, code: refused.DiagnosticCodes.Count == 0 ? "local-source-invalid" : refused.DiagnosticCodes[0], path: "/source");
        LocalEnvWorkspace workspace = ((EnvSchemaWorkspaceOutcome.Opened)outcome).Workspace;
        var form = workspace.Form;
        var origin = new CliLocalOrigin(workspace.Origin.Profile, command.EnvironmentDialect!, workspace.Origin.Losses,
            workspace.Origin.UninitializedManualInputs, form.Definition.Artifacts.Select(a => a.Id).ToArray(), command.Draft);
        CliCommandResult Fail(CliExitCode exit, string code) => CliResults.Failure(exit, code) with { LocalOrigin = origin };
        if (command.Operation == "check") return CliResults.Success() with { LocalOrigin = origin, Preparation = "not-evaluated" };
        if (command.Output == "-") return Fail(CliExitCode.Blocked, "restricted-stdout");
        if (command.Operation == "answer-schema")
        {
            byte[] schema = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.GenerateLocal(form.Definition));
            var result = CliResults.Success([new(Kind: "answer-schema", MediaType: "application/schema+json", Digest: null, Sensitivity: "public",
                CliResults.EmptyCoverage(), CliResults.Ready(), PathIntent: "output", WriteStatus: command.DryRun ? "planned" : "not-attempted")]) with
            { LocalOrigin = origin };
            if (command.DryRun) return result;
            ledger.Plan(invocation, command, result);
            ledger.BeginPublication();
            return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
                schema, invocation.Io.MaximumBytes, token), result, blockedRejections: true);
        }
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, command.InputRevision, token);
        foreach (var (key, value) in answers.Values)
            if (!form.SetValue(DefinitionPath.FromSegments([key]), value)) return Fail(CliExitCode.Validation, "answer-invalid");
        foreach (var omitted in answers.Omitted)
            if (!form.SetValue(omitted, null)) return Fail(CliExitCode.Validation, "answer-invalid");
        string[] ids = command.Artifacts ?? [command.Artifact!];
        var receipt = await workspace.PrepareAsync(ids, command.Draft, cancellationToken: token);
        if (receipt?.Succeeded != true)
        {
            token.ThrowIfCancellationRequested();
            var codes = receipt?.DiagnosticCodes;
            return Fail(codes?.Contains("value-required") == true ? CliExitCode.Incomplete : CliExitCode.Validation,
                codes is { Count: > 0 } ? codes[0] : "local-preparation-refused") with
            { Preparation = "incomplete" };
        }
        var validation = form.Validate();
        var coverage = new CliMachineCoverage(coveredKeys: validation.Fields.Where(f => f.IsActive && f.IsProvided && !f.HasError).Select(f => f.Id),
            missingKeys: validation.Fields.Where(f => f.IsRequired && !f.IsProvided).Select(f => f.Id));
        bool write = command.Operation is "create" or "bundle-create";
        var planned = CliResults.Success(receipt.ArtifactIds.Select(id => new CliMachineArtifact(
            Kind: "definition-artifact", MediaType: "text/plain", Digest: null, Sensitivity: "restricted",
            coverage, CliResults.Ready(), PathIntent: write ? "output" : "input", WriteStatus: write ? command.DryRun ? "planned" : "not-attempted" : "none")
        { Id = id, Completeness = receipt.IsDraft ? "deferred" : "complete" }).ToArray(),
            coverage, new("incomplete", missingKeys: receipt.IsDraft ? ["secret-deferred", "host-validation-required"] : ["host-validation-required"], blockedKeys: []))
            with
        { LocalOrigin = origin, Preparation = receipt.IsDraft ? "incomplete" : "ready" };
        if (!write || command.DryRun) return planned;
        CliCommandResult? reported = null;
        bool current = await workspace.ExportAsync(receipt, async (artifacts, currentToken) =>
        {
            currentToken.ThrowIfCancellationRequested();
            ledger.Plan(invocation, command, planned);
            ledger.BeginPublication();
            CliPublicationResult written;
            if (command.Operation == "bundle-create")
                written = await invocation.Io.Output.WriteBundleAsync(artifacts, command.Output!, invocation.Io.MaximumBytes, ledger.Record, currentToken);
            else
            {
                var bytes = artifacts.Single().Bytes;
                try { written = await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.Environment, bytes, invocation.Io.MaximumBytes, currentToken); }
                finally { if (MemoryMarshal.TryGetArray(bytes, out var segment)) CryptographicOperations.ZeroMemory(segment.AsSpan()); }
            }
            reported = ledger.Apply(written, planned, blockedRejections: true);
        }, token);
        // A write already attempted is a physical fact even after cancellation.
        return reported ?? (current ? planned : Fail(CliExitCode.Blocked, "local-preparation-retired"));
    }
}
