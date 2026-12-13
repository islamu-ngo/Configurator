namespace Configurator.Cli.IO;

/// <summary>Separates staging, create-only publication and cleanup for truthful ordered receipts.</summary>
internal interface ICliPublicFilePreparation : IDisposable
{
    ValueTask StageAsync(CancellationToken cancellationToken);
    ValueTask<bool> CommitAsync(CancellationToken cancellationToken);
}

