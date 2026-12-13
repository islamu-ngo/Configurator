using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliSecretHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(SecretRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, "0", cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        DefinitionPath path = DefinitionPath.Parse(command.Pointer!);
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken);
        DefinitionNode? node = DefinitionSecretOperations.Resolve(definition.Preparation, answers.Omitted, validation, path, out DefinitionLocationSegment[] location);
        if (node?.Secret is not { Acquisition: DefinitionSecretAcquisition.Local, Generation: not null } specification)
            return CliResults.Failure(CliExitCode.Blocked, code: "secret-operation-unavailable", path: "/input");
        bool derives = specification.Kind is DefinitionSecretKind.PasswordHash or DefinitionSecretKind.Digest;
        bool entered = derives && specification.Generation.Input == DefinitionSecretInput.Entered;
        if (entered != (command.SecretInput is not null))
            return CliResults.Failure(CliExitCode.Usage, "secret-operation-mismatch");
        bool sidecar = derives && specification.Generation.Input == DefinitionSecretInput.Generated;
        if (ValidateSidecar(command, sidecar) is { } error) return error;
        string[] destinations = sidecar ? [command.GeneratedPasswordOutput!, command.Output!] : [command.Output!];
        if (await CheckDestinationsAsync(command, invocation, destinations, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false) is { } failure) return failure;

        var target = new SecretTarget
        {
            Definition = definition,
            Answers = answers,
            Path = path,
            Validation = validation,
            Node = node,
            Location = location
        };
        return await GenerateAsync(command, invocation, ledger, target, destinations, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private sealed record SecretTarget
    {
        internal required Definition Definition { get; init; }
        internal required AnswerSnapshot Answers { get; init; }
        internal required DefinitionPath Path { get; init; }
        internal required DefinitionValidationResult Validation { get; init; }
        internal required DefinitionNode Node { get; init; }
        internal required DefinitionLocationSegment[] Location { get; init; }
    }

    private static CliCommandResult? ValidateSidecar(SecretRequest command, bool sidecar)
    {
        if (sidecar && command.GeneratedPasswordOutput is null)
            return CliResults.Failure(CliExitCode.Usage, "generated-password-output-required");
        if (!sidecar && command.GeneratedPasswordOutput is not null)
            return CliResults.Failure(CliExitCode.Usage, "generated-password-output-inapplicable");
        return null;
    }

    private static async Task<CliCommandResult?> CheckDestinationsAsync(SecretRequest command, CliExecution invocation,
        string[] destinations, CancellationToken cancellationToken)
    {
        var inputs = new List<string> { command.Definition!, command.Input! };
        if (command.SecretInput is { } secretPath) inputs.Add(secretPath);
        if (destinations.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Count() != destinations.Length
            || destinations.Any(destination => inputs.Where(input => input != "-")
                .Any(input => Path.GetFullPath(input) == Path.GetFullPath(destination))))
            return CliResults.Failure(CliExitCode.Usage, "secret-output-conflict");
        foreach (string destination in destinations)
            if (await invocation.Io.Output.CheckArtifactDestinationAsync(destination, cancellationToken).ConfigureAwait(continueOnCapturedContext: false) is not null)
                return CliResults.Failure(CliExitCode.Blocked, code: "secret-output-unavailable", path: "/output");
        return null;
    }

    private static async Task<CliCommandResult> GenerateAsync(SecretRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, SecretTarget target, string[] destinations, CancellationToken cancellationToken)
    {
        char[] input = [];
        try
        {
            if (command.SecretInput is not null)
            {
                int maximum = Math.Min(val1: invocation.Io.MaximumBytes, val2: 65_536);
                using CliInputBuffer buffer = await invocation.Io.Input.ReadAsync(command.SecretInput!, maximum, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                if (buffer.Bytes.Length > maximum)
                    return CliResults.Failure(CliExitCode.Data, code: "secret-input-limit", path: "/input");
                try
                {
                    var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                    input = new char[encoding.GetCharCount(buffer.Bytes.Span)];
                    encoding.GetChars(buffer.Bytes.Span, input);
                }
                catch (DecoderFallbackException) { return CliResults.Failure(CliExitCode.Data, code: "secret-input-encoding", path: "/input"); }
            }
            cancellationToken.ThrowIfCancellationRequested();
            using SecretGenerationResult generated = SecretGenerator.Generate(target.Node.Secret!, input);
            if (!generated.Succeeded)
                return CliResults.Failure(CliExitCode.Validation, code: generated.ErrorCode ?? "secret-generation-failed", path: "/input");
            cancellationToken.ThrowIfCancellationRequested();
            if ((command.GeneratedPasswordOutput is not null) != (generated.GeneratedPassword is not null))
                return CliResults.Failure(CliExitCode.Internal, "secret-result-invalid");
            return await PrepareAsync(command, invocation, ledger, target, generated, destinations, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(input.AsSpan()));
        }
    }

    private static async Task<CliCommandResult> PrepareAsync(SecretRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, SecretTarget target, SecretGenerationResult generated, string[] destinations,
        CancellationToken cancellationToken)
    {
        Definition definition = target.Definition;
        DefinitionNode node = target.Node;
        string value = generated.Output!.CopyValue();
        if (SecretValueValidator.Validate(node.Secret!, value).Count != 0
            || !DefinitionValidator.ValueValid(node, JsonSerializer.SerializeToElement(value)))
            return CliResults.Failure(CliExitCode.Validation, code: "secret-generated-value-invalid", path: "/input");
        AnswerSnapshot updated = DefinitionSecretOperations.Replace(target.Answers, target.Validation, target.Path, JsonSerializer.SerializeToElement(value));
        DefinitionValidationResult updatedValidation = DefinitionValidator.Validate(definition.Preparation, updated, cancellationToken);
        string fieldId = definition.Preparation.Fields.Single(field => field.Name == target.Path.Segments[0]).Id.ToString();
        if (updatedValidation.Nodes.Any(state => state.FieldId == fieldId
            && state.Location.Segments.SequenceEqual(target.Location) && state.HasError))
            return CliResults.Failure(CliExitCode.Validation, code: "secret-generated-value-invalid", path: "/input");
        bool sidecar = generated.GeneratedPassword is not null;
        byte[] answerBytes = AnswerSnapshotCodec.Serialize(updated);
        byte[] passwordBytes = [];
        try
        {
            if (sidecar) passwordBytes = generated.GeneratedPassword!.CopyUtf8Bytes();
            CliCommandResult result = CreateResult(definition, updatedValidation, sidecar);
            return await PublishAsync(command, invocation, ledger, result, destinations,
                answerBytes: answerBytes, passwordBytes: passwordBytes, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(answerBytes);
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static CliCommandResult CreateResult(Definition definition, DefinitionValidationResult updatedValidation, bool sidecar)
    {
        CliMachineCoverage coverage = CliResults.Coverage(updatedValidation);
        var readiness = updatedValidation.IsReady ? CliResults.Ready()
            : new CliMachineReadiness("incomplete", missingKeys: ["workspace-incomplete"], blockedKeys: []);
        var receipts = new List<CliMachineArtifact>();
        if (sidecar) receipts.Add(Receipt(kind: "generated-password", id: "generated-password-output", mediaType: "text/plain"));
        receipts.Add(Receipt(kind: "answer-snapshot", id: "answer-output", mediaType: "application/json"));
        return CliResults.Success(receipts, coverage, readiness) with
        { DefinitionDigest = definition.Digest.Value, Preparation = updatedValidation.IsReady ? "ready" : "incomplete" };
    }

    private static async Task<CliCommandResult> PublishAsync(SecretRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CliCommandResult result, string[] destinations, byte[] answerBytes, byte[] passwordBytes,
        CancellationToken cancellationToken)
    {
        ledger.Plan(result);
        var outcomes = new CliPublicationOutcome[destinations.Length];
        Array.Fill(outcomes, new(null));
        bool cleanupFailed = false;
        bool cancelled = false;
        for (int index = 0; index < destinations.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ledger.Record(index, "unknown");
            ledger.Cleanup("unknown");
            CliPublicationResult publication = await invocation.Io.Output.WriteArtifactAsync(destinations[index],
                ArtifactKind.Configuration, command.GeneratedPasswordOutput is not null && index == 0 ? passwordBytes : answerBytes,
                invocation.Io.MaximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            if (publication.Outcomes.Count != 1)
                return ledger.Preserve(CliResults.Failure(CliExitCode.Internal, "publication-status-invalid"));
            outcomes[index] = publication.Outcomes[0];
            ledger.Record(result.Artifacts[index].Id, outcomes[index]);
            cleanupFailed |= publication.CleanupFailed;
            cancelled |= publication.Cancelled;
            ledger.Cleanup(cleanupFailed ? "failed" : outcomes[index].Unknown ? "unknown" : "completed");
            if (ShouldStop(publication, outcomes[index])) break;
        }
        return ledger.Apply(new(outcomes, CleanupFailed: cleanupFailed, Cancelled: cancelled), result, blockedRejections: true);
    }

    private static bool ShouldStop(CliPublicationResult publication, CliPublicationOutcome outcome) =>
        publication.Cancelled || publication.CleanupFailed || outcome.Unknown || outcome.Result is not { Succeeded: true };

    private static CliMachineArtifact Receipt(string kind, string id, string mediaType) => new()
    {
        Kind = kind,
        Id = id,
        MediaType = mediaType,
        Sensitivity = "restricted",
        PathIntent = "output",
        WriteStatus = "not-attempted"
    };
}
