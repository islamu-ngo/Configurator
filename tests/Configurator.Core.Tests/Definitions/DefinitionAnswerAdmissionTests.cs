namespace Configurator.Core.Tests.Definitions;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Dotenv;

internal sealed class DefinitionAnswerAdmissionTests
{
    private const string Source = "# @type=array(items=boolean,encoding=json)\nFLAGS=\n# @type=record(values=boolean,encoding=json)\nMAP=\n";

    private static PreparationDefinition Open() => EnvSchemaLocalPreparation.Admit(Encoding.UTF8.GetBytes(Source),
        EnvironmentDestinationDialect.Compose, DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal)).Definition!;

    [Test]
    public async Task ReusesTheBoundedSnapshotAndItsLiteralOmissions()
    {
        var answers = AnswerSnapshotCodec.ParseJson(
            """{"answerContractVersion":"0.0.1","values":{"FLAGS":[false],"MAP":{"one":true}},"omitted":["/MAP/two"]}"""u8.ToArray(), 73);
        await Assert.That(DefinitionAnswerAdmission.AcceptsLocal(Open(), answers)).IsTrue();
        await Assert.That(answers.InputRevision).IsEqualTo(73L);
        await Assert.That(answers.Values["FLAGS"][0].GetBoolean()).IsFalse();
        await Assert.That(answers.Omitted.Single().ToPointer()).IsEqualTo("/MAP/two");
    }

    [Test]
    [Arguments("""{"flags":[]}""", "[]")]
    [Arguments("""{"FLAGS":{}}""", "[]")]
    [Arguments("""{"MAP":null}""", "[]")]
    [Arguments("{}", """["/FLAGS/0"]""")]
    [Arguments("{}", """["/MAP/key/child"]""")]
    public async Task RefusesUnaddressableEditsAndIncorrectContainers(string values, string omitted)
    {
        byte[] source = Encoding.UTF8.GetBytes($$"""{"answerContractVersion":"0.0.1","values":{{values}},"omitted":{{omitted}}}""");
        await Assert.That(DefinitionAnswerAdmission.AcceptsLocal(Open(), AnswerSnapshotCodec.ParseJson(source))).IsFalse();
    }

    [Test]
    public async Task AggregateValueWithinSnapshotLimitsStillRespectsOneFieldBudget()
    {
        var map = Enumerable.Range(start: 0, count: 2048).ToDictionary(index => new string('a', 30) + index, _ => false);
        var values = new Dictionary<string, JsonElement> { ["MAP"] = JsonSerializer.SerializeToElement(map) };
        await Assert.That(DefinitionAnswerAdmission.AcceptsLocal(Open(), new AnswerSnapshot(73, values))).IsFalse();
    }

    [Test]
    public async Task CancellationPrecedesAdmissionEvenWithoutFields()
    {
        var definition = Open();
        var answers = new AnswerSnapshot(73, new Dictionary<string, JsonElement>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(() => DefinitionAnswerAdmission.AcceptsLocal(definition, answers, cancellation.Token))
            .Throws<OperationCanceledException>();
    }
}
