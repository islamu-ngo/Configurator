namespace Configurator.Core.Tests.Definitions;

using Configurator.Core.Definitions;

public sealed class DefinitionArgumentBoundaryTests
{
    [Test]
    public async Task AnswerSnapshotRejectsMissingValuesBeforeCheckingRevision()
    {
        await Assert.That(() => new AnswerSnapshot(inputRevision: -1, values: null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task DiagnosticRejectsMissingCorrectionLocationBeforeProjection()
    {
        await Assert.That(() => new DefinitionDiagnostic(
            code: "synthetic-diagnostic", fieldId: "", location: null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ValueValidationRejectsMissingSchemaBeforeReadingValue()
    {
        await Assert.That(() => DefinitionValidator.ValueValid(schema: null!, value: default))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task SecretSearchRejectsMissingNodeBeforeTraversal()
    {
        await Assert.That(() => DefinitionSensitivityPolicy.ContainsSecret(node: null!))
            .Throws<ArgumentNullException>();
    }
}
