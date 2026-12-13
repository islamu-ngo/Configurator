namespace Configurator.Browser.State;

/// <summary>Outcome of explicitly retaining an admitted public definition for offline reopening.</summary>
internal enum BrowserOfflineRetentionStatus
{
    Retained,
    CapacityReached,
    StorageUnavailable,
    BusyInWorkspace,
    InvalidDefinition
}
