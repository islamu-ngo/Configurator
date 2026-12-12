namespace Configurator.Desktop.ViewModels;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Services;
using Configurator.Presentation;
using Configurator.Presentation.Intake;

/// <summary>Transfers a local workspace only when the active admission accepts the picked file.</summary>
internal sealed class DesktopDefinitionPicker(
    IMessenger messenger,
    IStorageDialogService dialogs,
    Func<string, Stream> openRead,
    Func<long> generation,
    Func<bool> disposed) : IDisposable
{
    private readonly EnvSchemaWorkspaceAdmission _localAdmission = new();
    private readonly object _localOpenGate = new();

    internal async Task<bool> SelectEnvSchemaAsync(string? dialect, CancellationToken cancellationToken)
    {
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(messenger, cancellationToken);
        if (operation is null) return false;
        bool accepted = false;
        try
        {
            accepted = await SelectAndOpenAsync(dialect, operation).ConfigureAwait(continueOnCapturedContext: true);
            return accepted;
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or InvalidOperationException)
        {
            // Containment reason: Turn workspace open or selection failures into a value-free status only for the current load operation.
            return operation.IsCurrent && Fail("env-schema-unreadable", generation(), DesktopStatusGuidance.DefinitionInvalid);
        }
        finally
        {
            if (!accepted && operation.IsCurrent)
                messenger.Send(new FocusRequestedMessage(dialect == "compose" ? "SelectComposeEnvSchema" : "SelectEnvSchema"));
        }
    }

    private async Task<bool> SelectAndOpenAsync(string? dialect, DesktopOperation operation)
    {
        var selected = await dialogs.SelectAsync(DesktopPathSelectionKind.EnvSchema, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
        if (!operation.IsCurrent || selected.Status == StorageSelectionStatus.Cancelled) return false;
        if (selected.Status != StorageSelectionStatus.Selected || selected.Value is null ||
            !AvaloniaStorageDialogService.TryGetLocalPath(selected.Value, out string path))
            return Fail("env-schema-selection-invalid", generation(), DesktopStatusGuidance.SelectionUnavailable);

        if (!await RetireAsync(operation).ConfigureAwait(continueOnCapturedContext: true)) return false;
        return await OpenAsync(path: path, dialect: dialect, operation).ConfigureAwait(continueOnCapturedContext: true);
    }

    private async Task<bool> RetireAsync(DesktopOperation operation)
    {
        Task<bool>? retire = null;
        messenger.Send(new LocalWorkspaceOpeningMessage(operation, result => retire = result));
        return retire is not null && await retire.ConfigureAwait(continueOnCapturedContext: true) && operation.IsCurrent;
    }

    private async Task<bool> OpenAsync(string path, string? dialect, DesktopOperation operation)
    {
        if (!path.EndsWith(".env.schema", StringComparison.OrdinalIgnoreCase))
            return Fail("env-schema-format", generation(), DesktopStatusGuidance.DefinitionInvalid);

        using var source = await BoundedFileInput.ReadAsync(() => new ValueTask<Stream>(openRead(path)),
            CompositionLimits.DefaultAggregateSourceBytes, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
        if (!operation.IsCurrent) return false;
        var chosen = dialect == "compose" ? EnvironmentDestinationDialect.Compose : EnvironmentDestinationDialect.DockerRun;
        var outcome = await Task.Run(() =>
        {
            lock (_localOpenGate)
            {
                operation.Token.ThrowIfCancellationRequested();
                return _localAdmission.Open(source.Bytes, chosen, DefinitionSessionPrivacy.NativeComplete,
                    DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal), operation.Token);
            }
        }, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
        if (outcome is EnvSchemaWorkspaceRefused refused)
            return operation.IsCurrent && Fail("definition-invalid:" + string.Join(",", refused.DiagnosticCodes),
                generation(), DesktopStatusGuidance.DefinitionInvalid);
        if (outcome is not EnvSchemaWorkspaceOpened opened) return false;
        bool accepted = false;
        try
        {
            if (!operation.IsCurrent) return false;
            Task<bool>? adoption = null;
            messenger.Send(new LocalWorkspaceOpenedMessage(operation, opened.Workspace, result => adoption = result));
            accepted = adoption is not null && await adoption.ConfigureAwait(continueOnCapturedContext: true);
            return accepted;
        }
        finally { if (!accepted) opened.Workspace.Dispose(); }
    }

    internal async Task<bool> SelectDefinitionAsync(Func<string, DesktopOperation, Task<bool>> loadPath,
        CancellationToken cancellationToken)
    {
        using DesktopOperation? operation = DesktopOperation.BeginAdmission(messenger, cancellationToken);
        if (operation is null) return false;
        bool accepted = false;
        long focusGeneration = operation.Generation;
        try
        {
            StorageSelection<Uri> selected = await dialogs.SelectAsync(DesktopPathSelectionKind.Definition, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
            string? path = ResolveSelection(selected, operation);
            if (path is null) return false;
            accepted = await loadPath(path, operation).ConfigureAwait(continueOnCapturedContext: true);
            return accepted;
        }
        catch (OperationCanceledException) { return false; }
        catch (ArgumentException)
        {
            messenger.Send(new StatusChangedMessage("selection-nonlocal", operation.Generation, DesktopStatusGuidance.SelectionNonlocal));
            return false;
        }
        catch (Exception exception) when (exception is NotSupportedException or IOException or
            UnauthorizedAccessException or InvalidOperationException)
        {
            // Containment reason: Convert supported picker failures to selection-unavailable rather than surfacing native dialog details.
            messenger.Send(new StatusChangedMessage("selection-unavailable", operation.Generation, DesktopStatusGuidance.SelectionUnavailable));
            return false;
        }
        finally
        {
            operation.Dispose();
            if (!accepted && !disposed() && focusGeneration == generation())
                messenger.Send(new FocusRequestedMessage("SelectDefinition"));
        }
    }

    private string? ResolveSelection(StorageSelection<Uri> selected, DesktopOperation operation)
    {
        if (!operation.IsCurrent || selected.Status == StorageSelectionStatus.Cancelled) return null;
        if (selected.Status == StorageSelectionStatus.Unavailable)
        {
            messenger.Send(new StatusChangedMessage("selection-unavailable", operation.Generation, DesktopStatusGuidance.SelectionUnavailable));
            return null;
        }
        if (selected.Status != StorageSelectionStatus.Selected || selected.Value is null ||
            !AvaloniaStorageDialogService.TryGetLocalPath(selected.Value, out string path))
        {
            messenger.Send(new StatusChangedMessage("selection-nonlocal", operation.Generation, DesktopStatusGuidance.SelectionNonlocal));
            return null;
        }
        return path;
    }

    private bool Fail(string status, long currentGeneration, DesktopStatusGuidance guidance)
    {
        messenger.Send(new StatusChangedMessage(status, currentGeneration, guidance));
        return false;
    }

    public void Dispose() => _localAdmission.Dispose();
}
