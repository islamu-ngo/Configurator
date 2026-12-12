namespace Configurator.Browser.Tests.Profiles;

using System.Text;
using System.Text.Json;
using Configurator.Browser.Profiles;
using Configurator.Browser.Worker.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

internal sealed partial class ProfileWorkerClientTests
{
    [Test]
    public async Task UnadoptedCandidateCannotDisclosePublicValuesOrCompose()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        codec.Release.SetResult(Profile(definition));
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput();
        ProfileWorkerRequest request = Request("unlock");
        using ProfileWorkerResult opened = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened.Reply.PublicValues).IsNull();
        await Assert.That(async () => await worker.ExecuteAsync(request with
        {
            RequestId = 2,
            Operation = "plan",
            ProfileReference = opened.Reply.ProfileReference
        }, input).ConfigureAwait(continueOnCapturedContext: true)).Throws<ProfileException>();
    }

    [Test]
    public async Task MissingConsentRejectsBeforeTheCryptoBoundary()
    {
        var codec = new HeldCodec();
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput();
        ProfileWorkerRequest request = Request("unlock") with
        {
            Authority = Authority() with { ConsentGranted = false }
        };
        await Assert.That(async () => await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true))
            .Throws<ProfileException>();
        await Assert.That(codec.Entered.Task.IsCompleted).IsFalse();
    }

    [Test]
    public async Task RetiringAWorkerDisposesALateUnlockedOwner()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        Task<ProfileWorkerResult> opening = worker.ExecuteAsync(Request("unlock"), input).AsTask();
        await codec.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        worker.Dispose();
        using UnlockedProfile profile = Profile(definition);
        codec.Release.SetResult(profile);
        await Assert.That(async () => await opening.ConfigureAwait(continueOnCapturedContext: true)).Throws<ObjectDisposedException>();
        await Assert.That(() => CompareBaselineCodec.Create(profile)).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task CompetingWorkerRequestIsRejectedRatherThanQueued()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        ProfileWorkerRequest first = Request("unlock");
        Task<ProfileWorkerResult> opening = worker.ExecuteAsync(first, input).AsTask();
        await codec.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await Assert.That(async () => await worker.ExecuteAsync(first with { RequestId = 2 }, input).ConfigureAwait(continueOnCapturedContext: true))
                .Throws<ProfileException>();
        }
        finally { codec.Release.TrySetResult(Profile(definition)); }
        using ProfileWorkerResult result = await opening.ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.Reply.Status).IsEqualTo("ok");
    }

    [Test]
    public async Task BlindValuesAppearOnlyInTheDeliberateDownload()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        codec.Release.SetResult(Profile(definition));
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        ProfileWorkerRequest request = Request("unlock");
        using ProfileWorkerResult opened = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(JsonSerializer.Serialize(opened.Reply, ProfileWorkerJsonContext.Default.ProfileWorkerReply))
            .DoesNotContain(Hidden);
        await Assert.That(opened.Output.Length).IsEqualTo(0);
        using ProfileWorkerResult adopted = await worker.ExecuteAsync(request with
        {
            RequestId = 2,
            Operation = "adopt",
            ProfileReference = opened.Reply.ProfileReference
        }, input).ConfigureAwait(continueOnCapturedContext: true);
        using var compose = new ProfileWorkerInput(definition: definition.CanonicalBytes,
            answers: """{"answerContractVersion":"0.0.1","values":{"endpoint":"new"},"omitted":[]}"""u8.ToArray());
        using ProfileWorkerResult download = await worker.ExecuteAsync(request with
        {
            RequestId = 3,
            Operation = "download",
            ProfileReference = opened.Reply.ProfileReference,
            ArtifactId = definition.Preparation.Artifacts[0].Id
        }, compose).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(Encoding.UTF8.GetString(download.Output.Span))
            .IsEqualTo($$"""{"endpoint":"new","token":"{{Hidden}}"}""");
        ReadOnlyMemory<byte> borrowed = download.Output;
        download.Dispose();
        await Assert.That(borrowed.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
    }

    [Test]
    public async Task BlindProfileCannotUseTheInspectableDisclosureChannel()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        codec.Release.SetResult(Profile(definition));
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        ProfileWorkerRequest request = Request("unlock");
        using ProfileWorkerResult opened = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        using ProfileWorkerResult adopted = await worker.ExecuteAsync(request with
        {
            RequestId = 2,
            Operation = "adopt",
            ProfileReference = opened.Reply.ProfileReference
        }, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await worker.ExecuteAsync(request with
        {
            RequestId = 3,
            Operation = "inspect",
            ProfileReference = opened.Reply.ProfileReference
        }, input).ConfigureAwait(continueOnCapturedContext: true)).Throws<ProfileException>();
    }

    [Test]
    public async Task ConfirmedWorkerRetirementConsumesTheOldOwnerBeforeReplacementOrPreparation()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        using UnlockedProfile predecessor = Profile(definition);
        codec.Release.SetResult(predecessor);
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput();
        ProfileWorkerRequest request = Request("unlock");
        using ProfileWorkerResult opened = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        request = request with { RequestId = 2, Operation = "adopt", ProfileReference = opened.Reply.ProfileReference };
        using ProfileWorkerResult adopted = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(adopted.Reply.RetainedPaths).IsEquivalentTo(["/token"]);
        using ProfileWorkerResult retired = await worker.ExecuteAsync(request with
        {
            RequestId = 3,
            Operation = "retire-field",
            ExcludedPaths = ["/token"]
        }, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(retired.Reply.Status).IsEqualTo("ok");
        await Assert.That(retired.Reply.RetainedPaths).IsEmpty();
        await Assert.That(retired.Output.Length).IsEqualTo(0);
        await Assert.That(() => CompareBaselineCodec.Create(predecessor)).Throws<ObjectDisposedException>();
        using var compose = new ProfileWorkerInput(definition: definition.CanonicalBytes,
            answers: """{"answerContractVersion":"0.0.1","values":{"endpoint":"new"},"omitted":[]}"""u8.ToArray());
        using ProfileWorkerResult refused = await worker.ExecuteAsync(request with
        {
            RequestId = 4,
            Operation = "download",
            ArtifactId = definition.Preparation.Artifacts[0].Id
        }, compose).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(refused.Reply.Status).IsEqualTo("not-ready");
        await Assert.That(refused.Output.Length).IsEqualTo(0);
    }

    [Test]
    public async Task ChangedConsentEpochCannotReuseAnOpaqueProfileReference()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        codec.Release.SetResult(Profile(definition));
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        ProfileWorkerRequest request = Request("unlock");
        using ProfileWorkerResult opened = await worker.ExecuteAsync(request, input).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(async () => await worker.ExecuteAsync(request with
        {
            RequestId = 2,
            Operation = "plan",
            ProfileReference = opened.Reply.ProfileReference,
            Authority = request.Authority with { ConsentEpoch = 2 }
        }, input).ConfigureAwait(continueOnCapturedContext: true)).Throws<ProfileException>();
    }
}
