namespace Configurator.Browser.Tests.Profiles;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Browser.Profiles;
using Configurator.Presentation;

internal sealed class ProfileWorkerAuthorityTests
{
    private const string Authority = """
        {
            "workspaceId": "cc19d015-c482-4f3d-93da-8d5534eddede",
            "generation": 1,
            "answerRevision": 0,
            "consentEpoch": 1,
            "consentGranted": false
        }
        """;

    [Test]
    [Arguments("workspaceId")]
    [Arguments("generation")]
    [Arguments("answerRevision")]
    [Arguments("consentEpoch")]
    [Arguments("consentGranted")]
    public async Task MissingAuthorityMemberCannotBecomeAnImplicitDefault(string member)
    {
        JsonObject authority = JsonNode.Parse(Authority)!.AsObject();
        await Assert.That(authority.Remove(member)).IsTrue();
        string incomplete = authority.ToJsonString();

        await Assert.That(() => ReadRequest(incomplete)).Throws<JsonException>();
        await Assert.That(() => ReadReply(incomplete)).Throws<JsonException>();
    }

    [Test]
    public async Task ReopeningAndReconsentingNeverReissueAuthorityAtTheSameRevision()
    {
        using var form = new DefinitionFormModel(BrowserFixture.Definition.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        var first = new BrowserWorkspaceAuthority { Ready = true };
        var replacement = new BrowserWorkspaceAuthority { Ready = true };
        ProfileWorkerAuthority issued = first.Capture(form);
        ProfileWorkerAuthority reopened = replacement.Capture(form);
        await Assert.That(issued.AnswerRevision).IsEqualTo(reopened.AnswerRevision);
        await Assert.That(issued.WorkspaceId).IsNotEqualTo(reopened.WorkspaceId);
        first.Ready = false;
        await Assert.That(first.Capture(form).ConsentGranted).IsFalse();
        ++first.ConsentEpoch;
        first.Ready = true;
        ProfileWorkerAuthority renewed = first.Capture(form);
        await Assert.That(renewed.ConsentGranted).IsTrue();
        await Assert.That(renewed).IsNotEqualTo(issued);
    }

    [Test]
    public async Task ExplicitZeroRevisionAndDeniedConsentSurviveBothDirections()
    {
        ProfileWorkerAuthority request = ReadRequest(Authority);
        ProfileWorkerAuthority reply = ReadReply(Authority);

        await Assert.That(request.AnswerRevision).IsEqualTo(0L);
        await Assert.That(request.ConsentGranted).IsFalse();
        await Assert.That(reply).IsEqualTo(request);
    }

    private static ProfileWorkerAuthority ReadRequest(string authority) =>
        JsonSerializer.Deserialize(
            $$"""{"authority":{{authority}},"requestId":1,"operation":"plan"}""",
            ProfileWorkerJsonContext.Default.ProfileWorkerRequest)!.Authority;

    private static ProfileWorkerAuthority ReadReply(string authority) =>
        JsonSerializer.Deserialize(
            $$"""{"authority":{{authority}},"requestId":1,"status":"invalid"}""",
            ProfileWorkerJsonContext.Default.ProfileWorkerReply)!.Authority;
}
