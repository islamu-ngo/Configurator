namespace Configurator.Core.Tests.EnvironmentTests;

internal static class EnvironmentContractExpectedVectors
{
    internal static readonly IReadOnlyList<DotenvRejectionFixture> DotenvRejections =
    [
        new(Name: "duplicate", Text: "SAFE_KEY=\nSAFE_KEY=\n", ExpectedCode: "dotenv-duplicate-key"),
        new(Name: "case-collision", Text: "SAFE_KEY=\nsafe_key=\n", ExpectedCode: "dotenv-key-case-collision"),
        new(Name: "missing-equals", Text: "SAFE_KEY\n", ExpectedCode: "dotenv-equals-missing"),
        new(Name: "inline-comment", Text: "SAFE_KEY=value # comment\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "unmatched-quote", Text: "SAFE_KEY=\"value\n", ExpectedCode: "dotenv-quote-invalid"),
        new(Name: "single-quote", Text: "SAFE_KEY='value'\n", ExpectedCode: "dotenv-quote-invalid"),
        new(Name: "unknown-escape", Text: "SAFE_KEY=\"value\\n\"\n", ExpectedCode: "dotenv-escape-invalid"),
        new(Name: "export", Text: "export SAFE_KEY=\n", ExpectedCode: "dotenv-export-forbidden"),
        new(Name: "command-substitution", Text: "SAFE_KEY=$(unsafe)\n", ExpectedCode: "dotenv-expansion-forbidden"),
        new(Name: "backticks", Text: "SAFE_KEY=`unsafe`\n", ExpectedCode: "dotenv-expansion-forbidden"),
        new(Name: "braced-expansion", Text: "SAFE_KEY=${UNSAFE}\n", ExpectedCode: "dotenv-expansion-forbidden"),
        new(Name: "dollar-expansion", Text: "SAFE_KEY=$UNSAFE\n", ExpectedCode: "dotenv-expansion-forbidden"),
        new(Name: "multiline-quote", Text: "SAFE_KEY=\"first\nsecond\"\n", ExpectedCode: "dotenv-multiline-forbidden"),
        new(Name: "injection-semicolon", Text: "SAFE_KEY=value;command\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "injection-pipe", Text: "SAFE_KEY=value|command\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "injection-ampersand", Text: "SAFE_KEY=value&command\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "injection-redirect", Text: "SAFE_KEY=value>file\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "malformed-name", Text: "bad-key=\n", ExpectedCode: "dotenv-key-invalid"),
        new(Name: "leading-space", Text: " SAFE_KEY=\n", ExpectedCode: "dotenv-whitespace-forbidden"),
        new(Name: "space-before-equals", Text: "SAFE_KEY =\n", ExpectedCode: "dotenv-whitespace-forbidden"),
        new(Name: "trailing-garbage", Text: "SAFE_KEY=\"safe\"garbage\n", ExpectedCode: "dotenv-trailing-syntax"),
        new(Name: "bom", Text: "\uFEFFSAFE_KEY=\n", ExpectedCode: "dotenv-bom-forbidden"),
        new(Name: "carriage-return", Text: "SAFE_KEY=\r\n", ExpectedCode: "dotenv-carriage-return-forbidden"),
        new(Name: "nul", Text: "SAFE_KEY=\0\n", ExpectedCode: "dotenv-control-character"),
        new(Name: "control", Text: "SAFE_KEY=\u0001\n", ExpectedCode: "dotenv-control-character"),
    ];
}

internal sealed record DotenvRejectionFixture(string Name, string Text, string ExpectedCode);
