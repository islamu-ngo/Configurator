namespace Configurator.Cli.Execution.Handlers;

using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

internal static class CliLocalPreparation
{
    private static readonly FrozenSet<string> Supported = DefinitionProfile.Capabilities.ToFrozenSet(StringComparer.Ordinal);

    internal static Task<CliCommandResult> CheckAsync(LocalSource source, CliExecution invocation, CancellationToken token) =>
        OpenAsync(source, invocation, draft: false, null, static (_, origin) =>
            Task.FromResult(CliResults.Success() with { LocalOrigin = origin, Preparation = "not-evaluated" }), token);

    internal static Task<CliCommandResult> SchemaAsync(LocalSource source, ArtifactDestination destination,
        CliExecution invocation, CancellationToken token) =>
        OpenAsync(source, invocation, draft: false, destination, (definition, origin) =>
            WriteSchemaAsync(destination, invocation, definition, origin, invocation.Ledger, token), token);

    internal static Task<CliCommandResult> PrepareAsync(LocalPreparationRequest request, CliExecution invocation, CancellationToken token) =>
        OpenAsync(request.Source, invocation, request.Draft, request.Destination, (definition, origin) =>
            PrepareAsync(request, invocation, definition, origin, invocation.Ledger, token), token);

    private static async Task<CliCommandResult> OpenAsync(LocalSource source, CliExecution invocation, bool draft,
        ArtifactDestination? destination, Func<PreparationDefinition, CliLocalOrigin, Task<CliCommandResult>> consume, CancellationToken token)
    {
        if (string.IsNullOrEmpty(source.Path) || source.Path == "-")
            return CliResults.Failure(CliExitCode.Usage, "local-input-selection");
        EnvSchemaLocalPreparationResult outcome;
        using (var buffer = await CliIoOperations.ReadAsync(invocation, source.Path, token).ConfigureAwait(continueOnCapturedContext: false))
            outcome = EnvSchemaLocalPreparation.Admit(buffer.Bytes, source.Dialect, Supported, token);
        if (outcome.Definition is not { } definition)
            return CliResults.Failure(CliExitCode.Data, code: outcome.DiagnosticCodes.Count == 0 ? "local-source-invalid" : outcome.DiagnosticCodes[0], path: "/source");
        var origin = new CliLocalOrigin
        {
            Profile = outcome.Origin.Profile,
            Dialect = source.Dialect == EnvironmentDestinationDialect.Compose ? "compose" : "docker-run",
            Losses = outcome.Origin.Losses,
            UninitializedManualInputs = outcome.Origin.UninitializedManualInputs,
            ArtifactIds = definition.Artifacts.Select(a => a.Id).ToArray(),
            DraftRequested = draft
        };
        if (destination?.Output == "-") return CliResults.Failure(CliExitCode.Blocked, "restricted-stdout") with { LocalOrigin = origin };
        return await consume(definition, origin).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> WriteSchemaAsync(ArtifactDestination command, CliExecution invocation,
        PreparationDefinition definition, CliLocalOrigin origin, CliOutcomeLedger ledger, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] schema = Encoding.UTF8.GetBytes(DefinitionAnswerSchemaGenerator.GenerateLocal(definition));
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
        ledger.Plan(result);
        ledger.BeginPublication();
        return ledger.Apply(await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.PublicTemplate,
            schema, invocation.Io.MaximumBytes, token).ConfigureAwait(continueOnCapturedContext: false), result, blockedRejections: true);
    }

    private static async Task<CliCommandResult> PrepareAsync(LocalPreparationRequest command, CliExecution invocation,
        PreparationDefinition definition, CliLocalOrigin origin, CliOutcomeLedger ledger, CancellationToken token)
    {
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, command.InputRevision, token).ConfigureAwait(continueOnCapturedContext: false);
        if (!DefinitionAnswerAdmission.AcceptsLocal(definition, answers, token))
            return CliResults.Failure(CliExitCode.Validation, "answer-invalid") with { LocalOrigin = origin };
        string[] ids = command.Artifacts;
        using var prepared = await DefinitionPreparationSession.PrepareAsync(definition, ids, answers, command.Draft,
            cancellationToken: token).ConfigureAwait(continueOnCapturedContext: false);
        if (!prepared.Succeeded) return Refusal(prepared, origin);

        // Draft validation may defer a required secret. Coverage always measures strict readiness.
        var validation = prepared.IsDraftMode ? DefinitionValidator.Validate(definition, answers, token) : prepared.Validation!;
        bool write = command.Destination is not null;
        CliCommandResult planned = Plan(command, validation, prepared, origin, write);
        if (!write || command.DryRun) return planned;
        return await ExportAsync(command, invocation, prepared.Artifacts, planned, ledger, token)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult Refusal(DefinitionPreparationResult prepared, CliLocalOrigin origin)
    {
        bool incomplete = prepared.Diagnostics.Any(item => item.Code == "value-required");
        return CliResults.Failure(incomplete ? CliExitCode.Incomplete : CliExitCode.Validation,
            prepared.Diagnostics.Count == 0 ? "local-preparation-refused" : prepared.Diagnostics[0].Code) with
        { LocalOrigin = origin, Preparation = "incomplete" };
    }

    private static CliCommandResult Plan(LocalPreparationRequest command, DefinitionValidationResult validation, DefinitionPreparationResult receipt,
        CliLocalOrigin origin, bool write)
    {
        var coverage = new CliMachineCoverage(
            coveredKeys: validation.Fields.Where(f => f.IsActive && f.IsProvided && !f.HasError).Select(f => f.Id.ToString()),
            missingKeys: validation.Fields.Where(f => f.IsRequired && !f.IsProvided).Select(f => f.Id.ToString()));
        return CliResults.Success(receipt.Artifacts.Select(artifact => new CliMachineArtifact
        {
            Kind = "definition-artifact",
            MediaType = "text/plain",
            Sensitivity = "restricted",
            PathIntent = write ? "output" : "input",
            WriteStatus = write ? command.DryRun ? "planned" : "not-attempted" : "none",
            Id = artifact.ArtifactId,
            Completeness = receipt.IsDraft ? "deferred" : "complete"
        }).ToArray(),
            coverage, new("incomplete", missingKeys: receipt.IsDraft ? ["secret-deferred", "host-validation-required"] : ["host-validation-required"], blockedKeys: []))
            with
        { LocalOrigin = origin, Preparation = receipt.IsDraft ? "incomplete" : "ready" };
    }

    private static async Task<CliCommandResult> ExportAsync(LocalPreparationRequest command, CliExecution invocation,
        IReadOnlyList<DefinitionArtifact> artifacts, CliCommandResult planned, CliOutcomeLedger ledger,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ledger.Plan(planned);
        ledger.BeginPublication();
        CliPublicationResult written;
        if (command.Bundle)
            written = await invocation.Io.Output.WriteBundleAsync(artifacts, command.Output!, invocation.Io.MaximumBytes, ledger.Record, token).ConfigureAwait(continueOnCapturedContext: false);
        else
        {
            var bytes = artifacts.Single().Bytes;
            try { written = await invocation.Io.Output.WriteArtifactAsync(command.Output!, ArtifactKind.Environment, bytes, invocation.Io.MaximumBytes, token).ConfigureAwait(continueOnCapturedContext: false); }
            finally { if (MemoryMarshal.TryGetArray(bytes, out var segment)) CryptographicOperations.ZeroMemory(segment.AsSpan()); }
        }
        // A write already attempted is a physical fact even after cancellation.
        return ledger.Apply(written, planned, blockedRejections: true);
    }
}
