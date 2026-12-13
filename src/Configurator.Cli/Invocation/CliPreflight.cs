namespace Configurator.Cli.Invocation;

internal sealed record CliPreflight(CliReceiptContext Route, string[] Arguments, bool Machine, string? Error = null)
{
    internal bool Help { get; init; }
    internal bool Version { get; init; }
}
