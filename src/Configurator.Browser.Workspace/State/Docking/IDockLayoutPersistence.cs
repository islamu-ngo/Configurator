namespace Configurator.Browser.State.Docking;

internal interface IDockLayoutPersistence
{
    Task<DockLayoutSnapshot?> LoadAsync(string layoutKey, CancellationToken cancellationToken = default);

    Task<bool> SaveAsync(DockLayoutSnapshot snapshot, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string layoutKey, CancellationToken cancellationToken = default);
}
