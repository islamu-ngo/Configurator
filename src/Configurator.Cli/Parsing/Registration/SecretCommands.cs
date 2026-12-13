namespace Configurator.Cli.Parsing.Registration;

internal static class SecretCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family("secret",
        CliCommandRegistry.Operation<SecretGenerateSettings>("generate", static (s, e, token) =>
            CliSecretHandlers.ExecuteAsync(new()
            {
                Definition = s.Definition!,
                Input = s.Input!,
                Pointer = s.Pointer!,
                Output = s.Output!,
                SecretInput = null,
                GeneratedPasswordOutput = s.GeneratedPasswordOutput
            }, e, e.Ledger, token)),
        CliCommandRegistry.Operation<SecretDeriveSettings>("derive", static (s, e, token) =>
            CliSecretHandlers.ExecuteAsync(new()
            {
                Definition = s.Definition!,
                Input = s.Input!,
                Pointer = s.Pointer!,
                Output = s.Output!,
                SecretInput = s.SecretInputStdin ? "-" : s.SecretInputFile!,
                GeneratedPasswordOutput = null
            }, e, e.Ledger, token)));
}
