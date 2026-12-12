namespace Configurator.Browser.Services.Docking;

internal enum DockLayoutChangeReason
{
    None = 0,
    Registration,
    UserAction,
    ViewportPolicy,
    SnapshotRestore,
    Reset,
    Refresh
}
