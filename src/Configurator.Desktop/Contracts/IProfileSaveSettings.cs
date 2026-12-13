namespace Configurator.Desktop.Contracts;

/// <summary>Settings consulted while sealing a profile and the destination for value-free save status.</summary>
internal interface IProfileSaveSettings
{
    int ModeIndex { get; }
    string Directory { get; }
    string EnvironmentContext { get; }
    bool UseDevice { get; }
    bool AcknowledgeDeviceOnly { get; }
    string DeviceKeyId { get; }
    string Status { set; }
}
