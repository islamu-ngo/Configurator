namespace Configurator.Desktop.ViewModels;

using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Definitions;
using Configurator.Desktop.Messages;
using Configurator.Desktop.Services;
using Configurator.Presentation;
using Configurator.Presentation.Intake;
using Configurator.Presentation.Store;

/// <summary>Coordinates remote and catalog admissions, disposing only providers created by the loader.</summary>
internal sealed class DesktopDefinitionSources : IDisposable
{
    private readonly IMessenger _messenger;
    private readonly DesktopDefinitionAdmission _admission;
    private readonly Func<long> _generation;
    private readonly IDefinitionRemoteFetcher _remoteFetcher;
    private readonly bool _ownsRemoteFetcher;
    private readonly bool _ownsStoreProvider;
    private bool _disposed;

    internal DesktopDefinitionSources(IMessenger messenger, DesktopDefinitionAdmission admission,
        Func<long> generation, IDefinitionRemoteFetcher? remoteFetcher, IDefinitionStoreProvider? storeProvider)
    {
        _messenger = messenger;
        _admission = admission;
        _generation = generation;
        _ownsRemoteFetcher = remoteFetcher is null;
        _remoteFetcher = remoteFetcher ?? new DefinitionRemoteFetcher();
        _ownsStoreProvider = storeProvider is null;
        StoreProvider = storeProvider ?? new EmbeddedDefinitionStoreProvider();
    }

    internal IDefinitionStoreProvider StoreProvider { get; }

    internal async Task<bool> FetchAsync(string url, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            _messenger.Send(new StatusChangedMessage("remote-uri-invalid", _generation(), DesktopStatusGuidance.RemoteUriInvalid));
            _messenger.Send(new FocusRequestedMessage("DefinitionUrl"));
            return false;
        }

        using DesktopOperation? operation = DesktopOperation.BeginAdmission(_messenger, cancellationToken);
        if (operation is null) return false;

        bool accepted = false;
        long focusGeneration = operation.Generation;
        try
        {
            DefinitionRemoteResult result = await _remoteFetcher.FetchAsync(url, operation.Token).ConfigureAwait(continueOnCapturedContext: true);
            if (!operation.IsCurrent) return false;
            accepted = result is DefinitionRemoteSuccess(var definition)
                ? await _admission.AdmitAsync(definition, operation).ConfigureAwait(continueOnCapturedContext: true)
                : ApplyRemoteFailure(result, _generation());
            return accepted;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            operation.Dispose();
            if (!accepted && !_disposed && focusGeneration == _generation())
                _messenger.Send(new FocusRequestedMessage("DefinitionUrl"));
        }
    }

    internal async Task<bool> OpenStoreProjectAsync(StoreProjectCardViewModel card,
        Action<Definition>? inspect, CancellationToken cancellationToken)
    {
        if (card.LatestRevision < 1)
        {
            _messenger.Send(new StatusChangedMessage("store-revision-not-found", _generation(), DesktopStatusGuidance.StoreOpenFailed));
            return false;
        }

        using DesktopOperation? operation = inspect is null
            ? DesktopOperation.BeginAdmission(_messenger, cancellationToken)
            : DesktopOperation.Begin(_messenger, "store-inspect", cancellationToken);
        if (operation is null) return false;
        try
        {
            DefinitionStoreResult result = await StoreProvider.OpenAsync(card.ProjectId, card.LatestRevision, operation.Token)
                .ConfigureAwait(continueOnCapturedContext: true);
            if (!operation.IsCurrent) return false;
            if (result is not DefinitionStoreSuccess(var definition))
                return ApplyStoreFailure(result, inspect is null ? _generation() : operation.Generation);
            if (inspect is null)
                return await _admission.AdmitAsync(definition, operation).ConfigureAwait(continueOnCapturedContext: true);
            inspect(definition);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private bool ApplyRemoteFailure(DefinitionRemoteResult result, long generation) => result switch
    {
        DefinitionRemoteInvalidUri => Fail("remote-uri-invalid", generation, DesktopStatusGuidance.RemoteUriInvalid),
        DefinitionRemoteBlockedHost => Fail("remote-host-blocked", generation, DesktopStatusGuidance.RemoteHostBlocked),
        DefinitionRemotePayloadTooLarge => Fail("remote-payload-limit", generation, DesktopStatusGuidance.RemotePayloadLimit),
        DefinitionRemoteNetworkError => Fail("remote-fetch-failed", generation, DesktopStatusGuidance.RemoteFetchFailed),
        DefinitionRemoteParseError => Fail("remote-definition-invalid", generation, DesktopStatusGuidance.DefinitionInvalid),
        _ => Fail("remote-fetch-failed", generation, DesktopStatusGuidance.RemoteFetchFailed)
    };

    private bool ApplyStoreFailure(DefinitionStoreResult result, long generation) => result switch
    {
        DefinitionStoreProjectNotFound => Fail("store-project-not-found", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreRevisionNotFound => Fail("store-revision-not-found", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreSnapshotMismatch => Fail("store-snapshot-mismatch", generation, DesktopStatusGuidance.StoreOpenFailed),
        DefinitionStoreCorruptAsset => Fail("store-asset-corrupt", generation, DesktopStatusGuidance.StoreOpenFailed),
        _ => Fail("store-open-failed", generation, DesktopStatusGuidance.StoreOpenFailed)
    };

    private bool Fail(string status, long generation, DesktopStatusGuidance guidance)
    {
        _messenger.Send(new StatusChangedMessage(status, generation, guidance));
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsRemoteFetcher) _remoteFetcher.Dispose();
        if (_ownsStoreProvider) (StoreProvider as IDisposable)?.Dispose();
    }
}
