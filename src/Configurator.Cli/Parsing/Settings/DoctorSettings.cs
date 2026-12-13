using Spectre.Console.Cli;

namespace Configurator.Cli.Parsing.Settings;

internal sealed class DoctorSettings : CliCommandSettings
{
    [CommandOption("--require <CAPABILITY>")]
    public string[]? Require { get; set; }

    protected override string? ValidateValues()
    {
        if (base.ValidateValues() is { } baseError) return baseError;
        if (Require is null) return null;
        foreach (string capability in Require)
        {
            if (!string.Equals(a: capability, b: "protected-write", StringComparison.Ordinal))
                return "doctor-capability-unknown";
        }
        return null;
    }
}

