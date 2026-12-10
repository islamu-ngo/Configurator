namespace Configurator.Cli;

internal static class CliArgumentPreflight
{
    private static readonly Dictionary<string, bool> ValueOptions = CliCommandRegistry.Families
        .SelectMany(family => family.Operations).SelectMany(operation => operation.Options)
        .GroupBy(option => option.Name, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First().RequiresValue, StringComparer.Ordinal);

    internal static CliMode Mode(IReadOnlyList<string> arguments) =>
        OptionTokens(arguments).Contains("--machine", StringComparer.Ordinal) ? CliMode.Machine : CliMode.Text;

    internal static CliPreflight Inspect(CliInvocation invocation)
    {
        string[] arguments = invocation.Arguments.ToArray();
        string[] tokens = OptionTokens(arguments).ToArray();
        bool machine = invocation.Mode == CliMode.Machine || tokens.Contains("--machine", StringComparer.Ordinal);
        bool text = tokens.Contains("--text", StringComparer.Ordinal);
        if (arguments.Length > 256 || arguments.Any(argument => argument.Length > 4096)
            || arguments.Sum(argument => System.Text.Encoding.UTF8.GetByteCount(argument) + 1) > 32_768)
            return Failure(machine, "argument-shape-invalid");
        if (arguments.Any(argument => argument.Any(char.IsControl)))
            return Failure(machine, "argument-shape-invalid");

        arguments = NormalizeModePosition(arguments);

        string family = "cli";
        string operation = "help";
        bool versionFlag = tokens.Contains("--version", StringComparer.Ordinal);
        bool help = arguments.Length == 0 || tokens.Any(token => token is "--help" or "-h");
        IReadOnlyList<CliOptionDescriptor>? options = null;
        int optionStart = 0;

        if (versionFlag)
        {
            if (machine && text)
                return Failure(machine, error: "mode-conflict", family: "cli", operation: "version");
            if (arguments.Any(argument => argument is not ("--version" or "--machine" or "--text")))
                return Failure(machine, error: "command-unknown", family: "cli", operation: "version");
            if (arguments.Count(argument => argument == "--version") > 1
                || arguments.Count(argument => argument == "--machine") > 1
                || arguments.Count(argument => argument == "--text") > 1)
                return Failure(machine, error: "option-duplicate", family: "cli", operation: "version");
            CliCommand versionCommand = new(Family: "cli", Operation: "version", machine, DryRun: false, Help: false, Definition: null, Artifact: null, Input: null, Baseline: null, Output: null, Key: null)
            {
                Version = true
            };
            return new(versionCommand, [], RunSpectre: true, null);
        }

        if (arguments.Length > 0 && !arguments[0].StartsWith('-'))
        {
            family = arguments[0];
            CliFamilyDescriptor? branch = CliCommandRegistry.Families.FirstOrDefault(item => item.Name == family);
            if (branch is null)
                return Failure(machine, "command-unknown");

            optionStart = 1;
            if (CliCommandRegistry.IsSingleOperationRootFamily(family))
            {
                operation = family;
                options = branch.Operations[0].Options;
            }
            else if (arguments.Length > 1 && !arguments[1].StartsWith('-'))
            {
                operation = arguments[1];
                if (!CliCommandRegistry.TryResolve(family: family, operation: operation, out CliOperationDescriptor? descriptor))
                    return Failure(machine, error: "operation-unknown", family: family);
                options = descriptor!.Options;
                optionStart = 2;
            }
            else
                help = true;
        }

        if (options is null)
        {
            // Root and branch admission must not expose framework-owned diagnostic/export routes.
            if (arguments.Skip(optionStart).Any(argument => argument is not ("--help" or "-h" or "--machine" or "--text")))
                return Failure(machine, error: "command-unknown", family: family);
            help = true;
        }

        if (machine && text)
            return Failure(machine, error: "mode-conflict", family: family, operation: operation);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string token in tokens)
        {
            string name = token.Split('=', 2)[0];
            if (name == "-h") name = "--help";
            bool singleton = name is "--machine" or "--text" or "--help" or "--version"
                || options?.Any(option => option.Name == name && !option.Repeatable) == true;
            if (singleton && !seen.Add(name))
                return Failure(machine, error: "option-duplicate", family: family, operation: operation);
        }

        var command = new CliCommand(Family: family, Operation: operation, machine, DryRun: false, help, Definition: null, Artifact: null, Input: null, Baseline: null, Output: null, Key: null);
        return new(command, NormalizeStandardIo(arguments, options), RunSpectre: true, null);
    }

    private static IEnumerable<string> OptionTokens(IReadOnlyList<string> arguments)
    {
        for (int index = 0; index < arguments.Count; index++)
        {
            string token = arguments[index];
            if (token == "--") yield break;
            if (!token.StartsWith('-')) continue;
            yield return token;
            if (!token.Contains('=') && ValueOptions.TryGetValue(token, out bool requiresValue) && requiresValue
                && index + 1 < arguments.Count && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
                index++;
        }
    }

    private static string[] NormalizeModePosition(string[] arguments)
    {
        var route = new List<string>(2);
        var modes = new List<string>();
        int index = 0;
        while (index < arguments.Length)
        {
            string argument = arguments[index];
            if (argument is "--machine" or "--text") modes.Add(argument);
            else if (!argument.StartsWith('-')) route.Add(argument);
            else break;
            index++;
            if (route.Count == 2 || route is ["doctor"] or ["info"]) break;
        }
        // Keep modes ahead of an option terminator and out of option values.
        return modes.Count == 0 ? arguments : [.. route, .. modes, .. arguments.Skip(index)];
    }

    private static string[] NormalizeStandardIo(string[] arguments, IReadOnlyList<CliOptionDescriptor>? options)
    {
        var normalized = new List<string>(arguments.Length);
        for (int index = 0; index < arguments.Length; index++)
        {
            string argument = arguments[index];
            if (argument == "--")
            {
                normalized.AddRange(arguments.Skip(index));
                break;
            }
            // Spectre strict parsing accepts a lone dash as an equals value, not a separate token.
            if (index + 1 < arguments.Length && arguments[index + 1] == "-"
                && options?.Any(option => option.Name == argument && option.RequiresValue) == true)
            {
                normalized.Add(argument + "=-");
                index++;
            }
            else normalized.Add(argument);
        }
        return normalized.ToArray();
    }

    private static CliPreflight Failure(bool machine, string error, string family = "cli", string operation = "help") =>
        new(new CliCommand(Family: family, Operation: operation, machine, DryRun: false, Help: false, Definition: null, Artifact: null, Input: null, Baseline: null, Output: null, Key: null), [], RunSpectre: false, error);
}
