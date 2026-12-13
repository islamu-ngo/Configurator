
namespace Configurator.Cli.Parsing.Binding;

internal static class CliReceiptBinding
{
    internal static CliReceiptContext Bind(string family, string operation, CliCommandSettings settings)
    {
        var paging = settings as ICliPageSettings;
        return new()
        {
            Family = family,
            Operation = operation,
            DryRun = settings is ICliDryRunSettings { DryRun: true },
            Artifacts = settings switch
            {
                BundleInputSettings bundle => bundle.Artifacts,
                ICliArtifactSettings { Artifact: { } artifact } => [artifact],
                _ => []
            },
            Detail = (settings as ICliDetailSettings)?.Detail,
            Offset = paging?.Offset ?? 0,
            Limit = paging?.Limit ?? 16,
            ExpectedDetailDigest = paging?.ExpectedDetailDigest
        };
    }
}

internal interface ICliPageSettings
{
    int Offset { get; }
    int Limit { get; }
    string? ExpectedDetailDigest { get; }
}

internal interface ICliDetailSettings : ICliPageSettings
{
    string? Detail { get; }
}

internal interface ICliArtifactSettings
{
    string? Artifact { get; }
}

internal interface ICliOutputSettings
{
    string? Output { get; }
}

internal interface ICliDryRunSettings : ICliOutputSettings
{
    bool DryRun { get; }
}
