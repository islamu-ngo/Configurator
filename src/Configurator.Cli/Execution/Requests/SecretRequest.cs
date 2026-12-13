namespace Configurator.Cli.Execution.Requests;

internal sealed record SecretRequest
{
    internal required string Definition { get; init; }
    internal required string Input { get; init; }
    internal required string Pointer { get; init; }
    internal required string Output { get; init; }
    internal string? SecretInput { get; init; }
    internal string? GeneratedPasswordOutput { get; init; }
}
