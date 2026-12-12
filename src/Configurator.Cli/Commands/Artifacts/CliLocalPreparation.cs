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
        if (string.IsNullOrEmpty(path) || path == "-" || !ValidSelection(command))
            return CliResults.Failure(CliExitCode.Usage, "local-input-selection");
        EnvironmentDestinationDialect dialect = Dialect(command);
        using var slot = new EnvSchemaWorkspaceAdmission();
        EnvSchemaWorkspaceOutcome outcome;
        using (var buffer = await CliIoOperations.ReadAsync(invocation, path, token).ConfigureAwait(continueOnCapturedContext: false))
            outcome = slot.Open(buffer.Bytes, dialect, DefinitionSessionPrivacy.NativeComplete, Supported, token);
        if (outcome is EnvSchemaWorkspaceRefused refused)
            return CliResults.Failure(CliExitCode.Data, code: refused.DiagnosticCodes.Count == 0 ? "local-source-invalid" : refused.DiagnosticCodes[0], path: "/source");
        LocalEnvWorkspace workspace = ((EnvSchemaWorkspaceOpened)outcome).Workspace;
        CliLocalOrigin origin = Origin(workspace, command);
        if (command.Operation == "check") return CliResults.Success() with { LocalOrigin = origin, Preparation = "not-evaluated" };
        if (command.Output == "-") return CliResults.Failure(CliExitCode.Blocked, "restricted-stdout") with { LocalOrigin = origin };
        if (command.Operation == "answer-schema")
            return await WriteSchemaAsync(command, invocation, workspace, origin, ledger, token)
                .ConfigureAwait(continueOnCapturedContext: false);
        return await PrepareAsync(command, invocation, workspace, origin, ledger, token)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static EnvironmentDestinationDialect Dialect(CliCommand command) => command.EnvironmentDialect == "compose"
        ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun;

    private static bool ValidSelection(CliCommand command) =>
        command.Root is null && command.Against is null && command.Tag is null && command.Answers is null &&
        command.ExpectedDetailDigest is null && command.Format is null or "dotenv";

    private static CliLocalOrigin Origin(LocalEnvWorkspace workspace, CliCommand command) => new()
    {
        Profile = workspace.Origin.Profile,
        Dialect = command.EnvironmentDialect!,
        Losses = workspace.Origin.Losses,
        UninitializedManualInputs = workspace.Origin.UninitializedManualInputs,
        ArtifactIds = workspace.Form.Definition.Artifacts.Select(a => a.Id).ToArray(),
        DraftRequested = command.Draft
    };

    private static async Task<CliCommandResult> WriteSchemaAsync(CliCommand command, CliInvocation invocation,
        LocalEnvWorkspace workspace, CliLocalOrigin origin, CliOutcomeLedger ledger, CancellationToken token)
    {
        byte[] schema = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.GenerateLocal(workspace.Form.Definition));
        var schemaReceipt = new CliMachineArtifact
        {
            Kind = "answer-schema",
            Id = "answer-schema",
            MediaType = "application/schema+json",
            Sensitivity = "public",
            PathIntent = "output",
            WriteStatus = command.DryRun ? "planned" : "not-attempted"
        };
        var result = CliResults.Success([schemaReceipt]) with { LocalOrigin = origin };
        if (command.DryRun) return result;
        ledger.Plan(invocation, command, result);
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
            schema, invocation.Io.MaximumBytes, token).ConfigureAwait(continueOnCapturedContext: false), result, blockedRejections: true);
    }

    private static async Task<CliCommandResult> PrepareAsync(CliCommand command, CliInvocation invocation,
        LocalEnvWorkspace workspace, CliLocalOrigin origin, CliOutcomeLedger ledger, CancellationToken token)
    {
        var form = workspace.Form;
        CliCommandResult Fail(CliExitCode exit, string code) => CliResults.Failure(exit, code) with { LocalOrigin = origin };
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, command.InputRevision, token).ConfigureAwait(continueOnCapturedContext: false);
        foreach (var (key, value) in answers.Values)
            if (!form.SetValue(DefinitionPath.FromSegments([key]), value)) return Fail(CliExitCode.Validation, "answer-invalid");
        foreach (var omitted in answers.Omitted)
            if (!form.SetValue(omitted, null)) return Fail(CliExitCode.Validation, "answer-invalid");
        string[] ids = command.Artifacts ?? [command.Artifact!];
        var receipt = await workspace.PrepareAsync(ids, command.Draft, cancellationToken: token).ConfigureAwait(continueOnCapturedContext: false);
        if (receipt?.Succeeded != true)
        {
            token.ThrowIfCancellationRequested();
            return Refusal(receipt, origin);
        }

        bool write = command.Operation is "create" or "bundle-create";
        CliCommandResult planned = Plan(command, workspace, receipt, origin, write);
        if (!write || command.DryRun) return planned;
        return await ExportAsync(command, invocation, workspace, receipt, planned, ledger, token)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult Refusal(LocalPreparationReceipt? receipt, CliLocalOrigin origin)
    {
        var codes = receipt?.DiagnosticCodes;
        return CliResults.Failure(codes?.Contains("value-required") == true ? CliExitCode.Incomplete : CliExitCode.Validation,
            codes is { Count: > 0 } ? codes[0] : "local-preparation-refused") with
        { LocalOrigin = origin, Preparation = "incomplete" };
    }

    private static CliCommandResult Plan(CliCommand command, LocalEnvWorkspace workspace, LocalPreparationReceipt receipt,
        CliLocalOrigin origin, bool write)
    {
        var validation = workspace.Form.Validate();
        var coverage = new CliMachineCoverage(
            coveredKeys: validation.Fields.Where(f => f.IsActive && f.IsProvided && !f.HasError).Select(f => f.Id.ToString()),
            missingKeys: validation.Fields.Where(f => f.IsRequired && !f.IsProvided).Select(f => f.Id.ToString()));
        return CliResults.Success(receipt.ArtifactIds.Select(id => new CliMachineArtifact
        {
            Kind = "definition-artifact",
            MediaType = "text/plain",
            Sensitivity = "restricted",
            PathIntent = write ? "output" : "input",
            WriteStatus = write ? command.DryRun ? "planned" : "not-attempted" : "none",
            Id = id,
            Completeness = receipt.IsDraft ? "deferred" : "complete"
        }).ToArray(),
            coverage, new("incomplete", missingKeys: receipt.IsDraft ? ["secret-deferred", "host-validation-required"] : ["host-validation-required"], blockedKeys: []))
            with
        { LocalOrigin = origin, Preparation = receipt.IsDraft ? "incomplete" : "ready" };
    }

    private static async Task<CliCommandResult> ExportAsync(CliCommand command, CliInvocation invocation,
        LocalEnvWorkspace workspace, LocalPreparationReceipt receipt, CliCommandResult planned, CliOutcomeLedger ledger,
        CancellationToken token)
    {
        CliCommandResult? reported = null;
        bool current = await workspace.ExportAsync(receipt, async (artifacts, currentToken) =>
        {
            currentToken.ThrowIfCancellationRequested();
            ledger.Plan(invocation, command, planned);
            ledger.BeginPublication();
            CliPublicationResult written;
            if (command.Operation == "bundle-create")
                written = await invocation.Io.Output.WriteBundleAsync(artifacts, command.Output!, invocation.Io.MaximumBytes, ledger.Record, currentToken).ConfigureAwait(continueOnCapturedContext: false);
            else
            {
                var bytes = artifacts.Single().Bytes;
                try { written = await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.Environment, bytes, invocation.Io.MaximumBytes, currentToken).ConfigureAwait(continueOnCapturedContext: false); }
                finally { if (MemoryMarshal.TryGetArray(bytes, out var segment)) CryptographicOperations.ZeroMemory(segment.AsSpan()); }
            }
            reported = ledger.Apply(written, planned, blockedRejections: true);
        }, token).ConfigureAwait(continueOnCapturedContext: false);
        // A write already attempted is a physical fact even after cancellation.
        return reported ?? (current ? planned : CliResults.Failure(CliExitCode.Blocked, "local-preparation-retired") with { LocalOrigin = planned.LocalOrigin });
    }
}
