namespace Configurator.Browser.Tests.Profiles;

using System.Text;
using System.Text.Json;
using Configurator.Browser.Profiles;
using Configurator.Browser.Worker.Profiles;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Microsoft.JSInterop;

internal sealed partial class ProfileWorkerClientTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ReconsentCannotAdoptAHeldUnlockOrClearItsBorrowEarly(bool replace, bool fault)
    {
        ProfileWorkerAuthority original = Authority();
        ProfileWorkerAuthority current = original;
        using var oldBridge = new RecordingModule { Succeed = true, HoldExecution = true };
        using var borrowing = new BorrowingRuntime(oldBridge);
        using var previous = new ProfileWorkerClient(borrowing, () => current);
        using var currentBridge = new RecordingModule { Succeed = true };
        using var runtime = new RecordingRuntime(currentBridge);
        using var replacement = new ProfileWorkerClient(runtime, () => current);
        bool reviewed = false;
        Task<ProfileWorkerReply> opening = previous.OpenAsync(Shape(), 0, "synthetic-old-passphrase"u8.ToArray(),
            _ => reviewed = true);
        try
        {
            await oldBridge.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            current = original with { ConsentGranted = false, ConsentEpoch = 2 };
            await Assert.That(async () => await OpenCurrentAsync().ConfigureAwait(continueOnCapturedContext: true)).Throws<ProfileException>();
            current = replace ? original with { WorkspaceId = Guid.NewGuid() } : original with { ConsentEpoch = 3 };
            // A transfer holds the global admission slot until it returns, even across a workspace switch.
            var busy = await Assert.That(async () => await OpenCurrentAsync().ConfigureAwait(continueOnCapturedContext: true)).Throws<ProfileException>();
            await Assert.That(busy!.Code).IsEqualTo(ProfileFailureCode.Busy);
            await Assert.That(borrowing.Password.AsSpan().SequenceEqual("synthetic-old-passphrase"u8)).IsTrue();
            await Assert.That(borrowing.Container.AsSpan().SequenceEqual(Shape())).IsTrue();
            if (fault) oldBridge.Release.TrySetException(new JSException("synthetic-old-fault"));
        }
        finally { oldBridge.Release.TrySetResult(); }
        var refusal = await Assert.That(async () => await opening.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true))
            .Throws<ProfileException>();
        await Assert.That(refusal!.Code).IsEqualTo(ProfileFailureCode.ModeRestricted);
        await Assert.That(refusal.Message.Contains("synthetic-", StringComparison.Ordinal)).IsFalse();
        await Assert.That(reviewed || oldBridge.Adopted || oldBridge.Downloaded).IsFalse();
        await Assert.That(oldBridge.Retired).IsTrue();
        await Assert.That(borrowing.Password.AsSpan().IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
        await Assert.That(borrowing.Container.AsSpan().IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
        ProfileWorkerReply adopted = await OpenCurrentAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(adopted.Authority).IsEqualTo(current);
        await Assert.That(currentBridge.Adopted).IsTrue();
        await Assert.That(currentBridge.Retired).IsFalse();

        Task<ProfileWorkerReply> OpenCurrentAsync() =>
            replacement.OpenAsync(Shape(), 0, "synthetic-current-passphrase"u8.ToArray(), _ => true);
    }

    private sealed class BorrowingRuntime(RecordingModule bridge) : IJSInProcessRuntime, IJSInProcessObjectReference
    {
        internal byte[] Password { get; private set; } = [];
        internal byte[] Container { get; private set; } = [];

        public TValue Invoke<TValue>(string identifier, params object?[]? args) =>
            identifier == "createBridge" ? (TValue)(object)this : bridge.Invoke<TValue>(identifier, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "import") return ValueTask.FromResult((TValue)(object)this);
            if (identifier == "execute")
            {
                Container = (byte[])args![2]!;
                Password = (byte[])args[3]!;
            }
            return bridge.InvokeAsync<TValue>(identifier, args);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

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
    public async Task RetiringAWorkerDisposesALateUnlockedOwnerWithoutErasingTheReplacement()
    {
        Definition definition = Definition();
        var codec = new HeldCodec();
        using var worker = new ProfileWorkerSession(codec);
        using var input = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        Task<ProfileWorkerResult> opening = worker.ExecuteAsync(Request("unlock"), input).AsTask();
        await codec.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        worker.Dispose();
        using UnlockedProfile profile = Profile(definition);

        // Separate dedicated workers can finish out of order even though one client admits a single transfer.
        var currentCodec = new HeldCodec();
        currentCodec.Release.SetResult(Profile(definition));
        using var current = new ProfileWorkerSession(currentCodec);
        using var currentInput = new ProfileWorkerInput(definition: definition.CanonicalBytes);
        ProfileWorkerRequest request = Request("unlock") with { Authority = Authority() with { WorkspaceId = Guid.NewGuid() } };
        using ProfileWorkerResult opened = await current.ExecuteAsync(request, currentInput).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(opened.Reply.DefinitionDigest).IsEqualTo(definition.Digest.Value);
        request = request with { Operation = "adopt", RequestId = 2, ProfileReference = opened.Reply.ProfileReference };
        using ProfileWorkerResult adopted = await current.ExecuteAsync(request, currentInput).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(adopted.Reply.Status).IsEqualTo("ok");
        using var compose = new ProfileWorkerInput(definition: definition.CanonicalBytes,
            answers: """{"answerContractVersion":"0.0.1","values":{"endpoint":"current"},"omitted":[]}"""u8.ToArray());
        using ProfileWorkerResult download = await current.ExecuteAsync(request with
        {
            Operation = "download",
            RequestId = 3,
            ArtifactId = definition.Preparation.Artifacts[0].Id
        }, compose).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> borrowed = download.Output;
        byte[] expected = Encoding.UTF8.GetBytes($$"""{"endpoint":"current","token":"{{Hidden}}"}""");
        await Assert.That(borrowed.Span.SequenceEqual(expected)).IsTrue();

        codec.Release.SetResult(profile);
        await Assert.That(async () => await opening.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true))
            .Throws<ObjectDisposedException>();
        await Assert.That(() => CompareBaselineCodec.Create(profile)).Throws<ObjectDisposedException>();
        await Assert.That(borrowed.Span.SequenceEqual(expected)).IsTrue();
        download.Dispose();
        await Assert.That(borrowed.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
        using ProfileWorkerResult plan = await current.ExecuteAsync(request with
        {
            Operation = "plan",
            RequestId = 4
        }, currentInput).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(plan.Reply.ProfileReference).IsEqualTo(adopted.Reply.ProfileReference);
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
