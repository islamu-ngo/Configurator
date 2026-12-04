namespace Configurator.Presentation.Tests;

using System.Text;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;

public sealed class EphemeralDefinitionTests
{
    [Test]
    public async Task RefusedSelectionRetiresReceiptAndCannotAdoptAnotherSessionsResult()
    {
        using var slot = new EnvSchemaWorkspaceAdmission();
        var supported = DefinitionProfile.Capabilities.ToHashSet(StringComparer.Ordinal);
        var bytes = Encoding.UTF8.GetBytes("# @public\nLABEL=\n");
        LocalEnvWorkspace Open() => ((EnvSchemaWorkspaceOutcome.Opened)slot.Open(bytes,
            EnvironmentDestinationDialect.Compose, DefinitionSessionPrivacy.NativeComplete, supported)).Workspace;
        var first = Open();
        await Assert.That(first.Form.EditValue(["LABEL"], "public-check")).IsTrue();
        string[] ids = [first.Form.Definition.Artifacts.Single().Id];
        var receipt = await first.PrepareAsync(ids, false);
        await Assert.That(receipt?.Succeeded).IsEqualTo(true);
        var refusal = slot.Open("{}"u8.ToArray(), EnvironmentDestinationDialect.Compose,
            DefinitionSessionPrivacy.NativeComplete, supported);
        await Assert.That(refusal is EnvSchemaWorkspaceOutcome.Refused).IsTrue();
        var next = Open();
        await Assert.That(first.WorkspaceId != next.WorkspaceId && first.SessionId != next.SessionId).IsTrue();
        await Assert.That(next.Form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(await next.ExportAsync(receipt!, (_, _) => throw new InvalidOperationException())).IsFalse();
        await Assert.That(await first.ExportAsync(receipt!, (_, _) => throw new InvalidOperationException())).IsFalse();
        await Assert.That(slot.Open(bytes, EnvironmentDestinationDialect.Compose, DefinitionSessionPrivacy.NativeComplete,
            new HashSet<string>(StringComparer.Ordinal)) is EnvSchemaWorkspaceOutcome.Refused).IsTrue();
        await Assert.That(slot.Open(bytes, EnvironmentDestinationDialect.Compose, DefinitionSessionPrivacy.BrowserSecretsEnabled,
            supported) is EnvSchemaWorkspaceOutcome.Refused).IsTrue();
    }
}
