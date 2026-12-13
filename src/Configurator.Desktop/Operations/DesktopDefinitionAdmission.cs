namespace Configurator.Desktop.Operations;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Messages;
using Configurator.Presentation;

/// <summary>Retains the candidate form until the shell accepts ownership of the replacement.</summary>
internal sealed class DesktopDefinitionAdmission(
    IMessenger messenger,
    Func<string, Stream> openRead,
    Func<long> currentGeneration)
{
    private const string InvalidFormat = "definition-invalid:source-format-invalid";

    internal async Task<bool> LoadPathAsync(string path, DesktopOperation operation)
    {
        try
        {
            DefinitionSourceFormat? format = Path.GetExtension(path).ToUpperInvariant() switch
            {
                ".JSON" => DefinitionSourceFormat.Json,
                ".YAML" or ".YML" => DefinitionSourceFormat.Yaml,
                _ => null
            };
            if (format is null) return Fail(InvalidFormat, operation.Generation);
            using BoundedFileInput source = await BoundedFileInput.ReadAsync(() => new ValueTask<Stream>(openRead(path)),
                ProtectedArtifactWriter.MaximumBytes, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
            return operation.IsCurrent && await LoadBytesAsync(source.Bytes, format.Value, operation, WorkspaceReplacementMode.Interactive).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (InvalidDataException)
        {
            return operation.IsCurrent && Fail("definition-invalid:source-limit", operation.Generation);
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Containment reason: Reject the unreadable definition without exposing its path or notifying a superseded load.
            return operation.IsCurrent && Fail("definition-unreadable", operation.Generation);
        }
    }

    internal async Task<bool> LoadBytesAsync(ReadOnlyMemory<byte> source, DefinitionSourceFormat format,
        DesktopOperation operation, WorkspaceReplacementMode mode)
    {
        Func<ReadOnlyMemory<byte>, Definition>? parse = format switch
        {
            DefinitionSourceFormat.Json => DefinitionSourceCodec.ParseJson,
            DefinitionSourceFormat.Yaml => DefinitionSourceCodec.ParseYaml,
            _ => null
        };
        if (parse is null) return Fail(InvalidFormat, operation.Generation);
        try
        {
            Definition definition = mode == WorkspaceReplacementMode.Interactive
                ? await Task.Run(() => parse(source), operation.Token).ConfigureAwait(continueOnCapturedContext: true)
                : parse(source);
            return operation.IsCurrent && await AdmitAsync(definition, operation, mode).ConfigureAwait(continueOnCapturedContext: true);
        }
        catch (DefinitionException exception)
        {
            return operation.IsCurrent && Fail($"definition-invalid:{exception.Code}", currentGeneration());
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { return false; }
    }

    internal async Task<bool> AdmitAsync(Definition definition, DesktopOperation operation,
        WorkspaceReplacementMode mode = WorkspaceReplacementMode.Interactive)
    {
        DefinitionFormModel? candidate = null;
        try
        {
            candidate = new DefinitionFormModel(definition.Preparation);
            var request = messenger.Send(new WorkspaceReplacementRequestedMessage
            {
                Operation = operation,
                Release = definition,
                Candidate = candidate,
                ExpectedForm = operation.ExpectedForm,
                ExpectedRevision = operation.ExpectedRevision,
                Mode = mode
            });
            if (!request.HasReceivedResponse || !await request.Response.ConfigureAwait(continueOnCapturedContext: true)) return false;
            candidate = null;
            return true;
        }
        finally { candidate?.Dispose(); }
    }

    private bool Fail(string status, long generation)
    {
        messenger.Send(new StatusChangedMessage(status, generation, DesktopStatusGuidance.DefinitionInvalid));
        return false;
    }
}
