using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Secrets;

namespace Configurator.Cli;

internal static class CliSecretHandlers
{
    internal static async Task<CliCommandResult> ExecuteAsync(CliCommand command, CliInvocation invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        Definition definition = await CliIoOperations.DefinitionAsync(invocation, command.Definition!, cancellationToken);
        AnswerSnapshot answers = await CliIoOperations.AnswersAsync(invocation, command.Input!, "0", cancellationToken);
        DefinitionPath path = DefinitionPath.Parse(command.Pointer!);
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, answers, cancellationToken);
        DefinitionNode? node = DefinitionSecretOperations.Resolve(definition.Preparation, answers.Omitted, validation, path, out DefinitionLocationSegment[] location);
        if (node?.Secret is not { Acquisition: DefinitionSecretAcquisition.Local, Generation: not null } specification)
            return CliResults.Failure(CliExitCode.Blocked, code: "secret-operation-unavailable", path: "/input");
        bool derives = specification.Kind is DefinitionSecretKind.PasswordHash or DefinitionSecretKind.Digest;
        bool entered = derives && specification.Generation.Input == DefinitionSecretInput.Entered;
        if (entered != (command.Operation == "derive"))
            return CliResults.Failure(CliExitCode.Usage, "secret-operation-mismatch");
        bool sidecar = derives && specification.Generation.Input == DefinitionSecretInput.Generated;
        if (sidecar && command.GeneratedPasswordOutput is null)
            return CliResults.Failure(CliExitCode.Usage, "generated-password-output-required");
        if (!sidecar && command.GeneratedPasswordOutput is not null)
            return CliResults.Failure(CliExitCode.Usage, "generated-password-output-inapplicable");
        string[] destinations = sidecar ? [command.GeneratedPasswordOutput!, command.Output!] : [command.Output!];
        var inputs = new List<string> { command.Definition!, command.Input! };
        if (command.SecretInput is { } secretPath) inputs.Add(secretPath);
        if (destinations.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).Count() != destinations.Length
            || destinations.Any(destination => inputs.Where(input => input != "-")
                .Any(input => Path.GetFullPath(input) == Path.GetFullPath(destination))))
            return CliResults.Failure(CliExitCode.Usage, "secret-output-conflict");
        foreach (string destination in destinations)
            if (await invocation.Io.Output.CheckArtifactDestinationAsync(destination, cancellationToken) is not null)
                return CliResults.Failure(CliExitCode.Blocked, code: "secret-output-unavailable", path: "/output");

        char[] input = [];
        byte[] answerBytes = [];
        byte[] passwordBytes = [];
        try
        {
            if (entered)
            {
                int maximum = Math.Min(val1: invocation.Io.MaximumBytes, val2: 65_536);
                using CliInputBuffer buffer = await invocation.Io.Input.ReadAsync(command.SecretInput!, maximum, cancellationToken);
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
            using SecretGenerationResult generated = SecretGenerator.Generate(specification, input);
            if (!generated.Succeeded)
                return CliResults.Failure(CliExitCode.Validation, code: generated.ErrorCode ?? "secret-generation-failed", path: "/input");
            cancellationToken.ThrowIfCancellationRequested();
            if (sidecar != (generated.GeneratedPassword is not null))
                return CliResults.Failure(CliExitCode.Internal, "secret-result-invalid");
            string value = generated.Output!.CopyValue();
            if (SecretValueValidator.Validate(specification, value).Count != 0
                || !DefinitionValidator.ValueValid(node, JsonSerializer.SerializeToElement(value)))
                return CliResults.Failure(CliExitCode.Validation, code: "secret-generated-value-invalid", path: "/input");
            AnswerSnapshot updated = DefinitionSecretOperations.Replace(answers, validation, path, JsonSerializer.SerializeToElement(value));
            DefinitionValidationResult updatedValidation = DefinitionValidator.Validate(definition.Preparation, updated, cancellationToken);
            FieldDefinition field = definition.Preparation.Fields.Single(field => field.Name == path.Segments[0]);
            if (updatedValidation.Nodes.Any(state => state.FieldId == field.Id
                && state.Location.Segments.SequenceEqual(location) && state.HasError))
                return CliResults.Failure(CliExitCode.Validation, code: "secret-generated-value-invalid", path: "/input");
            var coverage = new CliMachineCoverage(coveredKeys: updatedValidation.Fields.Where(item => item.IsActive && item.IsProvided && !item.HasError).Select(item => item.Id),
                missingKeys: updatedValidation.Fields.Where(item => item.IsRequired && (!item.IsProvided || item.HasError)).Select(item => item.Id));
            var readiness = updatedValidation.IsReady ? CliResults.Ready()
                : new CliMachineReadiness("incomplete", missingKeys: ["workspace-incomplete"], blockedKeys: []);
            answerBytes = AnswerSnapshotCodec.Serialize(updated);
            if (sidecar) passwordBytes = generated.GeneratedPassword!.CopyUtf8Bytes();
            var receipts = new List<CliMachineArtifact>();
            if (sidecar) receipts.Add(Receipt(kind: "generated-password", id: "generated-password-output", mediaType: "text/plain"));
            receipts.Add(Receipt(kind: "answer-snapshot", id: "answer-output", mediaType: "application/json"));
            CliCommandResult result = CliResults.Success(receipts, coverage, readiness) with
            { DefinitionDigest = definition.Digest.Value, Preparation = updatedValidation.IsReady ? "ready" : "incomplete" };
            ledger.Plan(invocation, command, result);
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
                    ArtifactKind.Configuration, sidecar && index == 0 ? passwordBytes : answerBytes,
                    invocation.Io.MaximumBytes, cancellationToken);
                if (publication.Outcomes.Count != 1)
                    return ledger.Preserve(CliResults.Failure(CliExitCode.Internal, "publication-status-invalid"));
                outcomes[index] = publication.Outcomes[0];
                ledger.Record(receipts[index].Id, outcomes[index]);
                cleanupFailed |= publication.CleanupFailed;
                cancelled |= publication.Cancelled;
                ledger.Cleanup(cleanupFailed ? "failed" : outcomes[index].Unknown ? "unknown" : "completed");
                if (cancelled || cleanupFailed || outcomes[index].Unknown || outcomes[index].Result is not { Succeeded: true }) break;
            }
            return ledger.Apply(new(outcomes, CleanupFailed: cleanupFailed, Cancelled: cancelled), result, blockedRejections: true);

            CliMachineArtifact Receipt(string kind, string id, string mediaType) =>
                new(Kind: kind, MediaType: mediaType, Digest: null, Sensitivity: "restricted", coverage, readiness, PathIntent: "output", WriteStatus: "not-attempted") { Id = id };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(input.AsSpan()));
            CryptographicOperations.ZeroMemory(answerBytes);
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

}
