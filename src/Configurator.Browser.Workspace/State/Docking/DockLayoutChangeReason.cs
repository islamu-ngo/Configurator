namespace Configurator.Browser.State.Docking;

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
