namespace Configurator.Cli.Parsing.Registration;

internal static class DefinitionCommands
{
    internal static CliFamilyDescriptor Descriptor { get; } = CliCommandRegistry.Family(
        "definition",
        Operation<DefinitionInitSettings>("init", static (s, e, token) =>
            CliDefinitionInitializationHandler.ExecuteAsync(s.Bind(), e, e.Ledger, token)),
        Operation<LocalCheckSettings>("check", static (s, e, token) => s.SourceFormat is not null
            ? CliLocalPreparation.CheckAsync(CliLocalBinding.Source(s, s.Source), e, token)
            : CliDefinitionHandlers.CheckAsync(new() { Root = s.Root, Source = s.Source, Against = s.Against }, e, token), supportsPaging: true),
        Operation<DefinitionLintSettings>("lint", static (s, e, token) =>
            CliDefinitionHandlers.LintAsync(new()
            {
                Root = s.Root,
                Source = s.Source,
                Against = s.Against,
                Strict = s.Strict,
                Quality = s.Quality
            }, e, token), supportsPaging: true),
        Operation<DefinitionInspectSettings>("inspect", static (s, e, token) =>
            CliDefinitionHandlers.InspectAsync(new()
            {
                Root = s.Root,
                Source = s.Source,
                Offset = s.Offset,
                Limit = s.Limit,
                ExpectedDetailDigest = s.ExpectedDetailDigest,
                Tag = null
            }, e, token), supportsPaging: true),
        Operation<DefinitionDescribeSettings>("describe", static (s, e, token) =>
            CliDefinitionHandlers.DescribeAsync(new()
            {
                Root = s.Root,
                Source = s.Source,
                Offset = s.Offset,
                Limit = s.Limit,
                ExpectedDetailDigest = s.ExpectedDetailDigest,
                Tag = s.Tag
            }, e, token), supportsPaging: true),
        Operation<DefinitionDiffSettings>("diff", static (s, e, token) =>
            CliDefinitionDiffHandler.ExecuteAsync(new() { Root = s.Root, Source = s.Source, Against = s.Against }, e, token)),
        Operation<DefinitionTestSettings>("test", static (s, e, token) =>
            CliDefinitionFixtureHandler.ExecuteAsync(new() { Root = s.Root, Source = s.Source, Fixtures = s.Fixtures! }, e, token)),
        Operation<DefinitionAnswerSchemaSettings>("answer-schema", static (s, e, token) => s.SourceFormat is not null
            ? CliLocalPreparation.SchemaAsync(CliLocalBinding.Source(s, s.Definition), new(s.Output, s.DryRun), e, token)
            : CliDefinitionHandlers.AnswerSchemaAsync(new(Definition: s.Definition!, Output: s.Output, s.DryRun, s.Tag), e, e.Ledger, token)),
        Operation<DefinitionBuildSettings>("build", static (s, e, token) =>
            CliDefinitionHandlers.BuildAsync(new() { Root = s.Root, Source = s.Source, Against = s.Against, Output = s.Output, IdMap = s.IdMap }, e, token)),
        Operation<DefinitionCandidateSettings>("revise", static (s, e, token) =>
            CliDefinitionHandlers.ReviseAsync(new() { Root = s.Root, Source = s.Source, Against = s.Against, Output = s.Output }, e, token)));

    private static CliOperationDescriptor Operation<TSettings>(string name,
        Func<TSettings, CliExecution, CancellationToken, Task<CliCommandResult>> execute, bool supportsPaging = false)
        where TSettings : CliCommandSettings =>
        CliCommandRegistry.Operation<TSettings>(name, (settings, execution, token) =>
            CliDefinitionHandlers.RunAsync(() => execute(settings, execution, token), execution.Ledger), supportsPaging);
}
