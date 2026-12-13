namespace Configurator.Desktop.Contracts;

/// <summary>Retrieves and admits a public remote definition without workspace data.</summary>
internal interface IDefinitionRemoteFetcher : IDisposable
{
    Task<DefinitionRemoteResult> FetchAsync(string address, CancellationToken cancellationToken = default);
}
