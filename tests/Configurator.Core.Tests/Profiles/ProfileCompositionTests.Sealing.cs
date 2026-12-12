namespace Configurator.Core.Tests.Profiles;

using System.Text;
using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;

internal sealed partial class ProfileCompositionTests
{
    [Test]
    public async Task ScopedSealingPreservesBlindModeAndEmbedsValidatedUpgrade()
    {
        Definition source = Definition(Properties, required: ["token"]);
        Definition target = Definition(Properties, 2, ["token"]);
        using UnlockedProfile profile = Profile(source, $$"""{"token":"{{Hidden}}","endpoint":"old"}""");
        using var input = new ProfileCompositionInput(profile, target, Answers("""{"endpoint":"new"}"""));
        using var codec = new PayloadBoundary();
        Guid snapshotId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        using ProfileSealedSnapshot sealedSnapshot = await ProfileArtifactComposer.SealAsync(input, codec,
            snapshotId, new ReadOnlyMemory<byte>[] { "synthetic-portable"u8.ToArray() }).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(sealedSnapshot.Reference.ProfileId).IsEqualTo(profile.ProfileId);
        await Assert.That(sealedSnapshot.Reference.SnapshotId).IsEqualTo(snapshotId);
        await Assert.That(codec.Admitted!.Mode).IsEqualTo(ProfileProtectionMode.ImportUpgradeOnly);
        await Assert.That(codec.Admitted.DefinitionDigest).IsEqualTo(target.Digest);
        await Assert.That(() => ProfilePayloadCodec.InspectAnswers(codec.Admitted)).Throws<ProfileException>();
        await Assert.That(codec.SourceLocator).IsEqualTo("synthetic-source");
        await Assert.That(codec.EnvironmentContext).IsEqualTo("synthetic-environment");
        await Assert.That(codec.BorrowedPayload.Length > 0 && codec.BorrowedPayload.Span.IndexOfAnyExcept((byte)0) == -1).IsTrue();

        using var reopened = new ProfileCompositionInput(codec.Admitted, target, Answers("{}"));
        ProfileArtifactResult result = ProfileArtifactComposer.Compose(reopened, target.Preparation.Artifacts[0].Id);
        using ProfileArtifact? artifact = result.Artifact;
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(await Download(artifact!).ConfigureAwait(continueOnCapturedContext: false)).IsEqualTo($$"""{"endpoint":"new","token":"{{Hidden}}"}""");
        input.Dispose();
        await Assert.That(() => sealedSnapshot.CopyContainer()).Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LateSealingResultIsClearedAfterCancellationOrScopeRetirement(bool cancel)
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        using var codec = new PayloadBoundary(gated: true);
        using var cancellation = new CancellationTokenSource();
        Task<ProfileSealedSnapshot> pending = ProfileArtifactComposer.SealAsync(input, codec, Guid.NewGuid(),
            new ReadOnlyMemory<byte>[] { "synthetic-portable"u8.ToArray() }, cancellationToken: cancellation.Token).AsTask();
        await codec.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: false);
        if (cancel) await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: false);
        else input.Dispose();
        codec.Release.SetResult();
        if (cancel) await Assert.That(async () => await pending.ConfigureAwait(continueOnCapturedContext: false)).Throws<OperationCanceledException>();
        else await Assert.That(async () => await pending.ConfigureAwait(continueOnCapturedContext: false)).Throws<ObjectDisposedException>();
        await Assert.That(codec.Ciphertext.AsSpan().IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
        await Assert.That(codec.BorrowedPayload.Span.IndexOfAnyExcept((byte)0)).IsEqualTo(-1);
    }

    [Test]
    public async Task DeviceOnlyScopedSealingRequiresAcknowledgementOfThisProfile()
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, "{}");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        using var codec = new PayloadBoundary { DeviceRecipientId = Guid.NewGuid() };
        await Assert.That(async () => await ProfileArtifactComposer.SealAsync(input, codec, Guid.NewGuid(), [],
            Guid.NewGuid()).ConfigureAwait(continueOnCapturedContext: false)).Throws<ProfileRecoveryException>();
        await Assert.That(codec.Entered.Task.IsCompleted).IsFalse();
        using ProfileSealedSnapshot result = await ProfileArtifactComposer.SealAsync(input, codec, Guid.NewGuid(), [],
            profile.ProfileId).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(result.Reference.PortableRecoveryConfigured).IsFalse();
        await Assert.That(result.Reference.DeviceRecipientId).IsEqualTo(codec.DeviceRecipientId);
    }

    [Test]
    public async Task PortablePolicyAndCodecConsumeTheSameOwnedRecipientSnapshot()
    {
        Definition definition = Definition(Properties);
        using UnlockedProfile profile = Profile(definition, "{}");
        using var input = new ProfileCompositionInput(profile, definition, Answers("{}"));
        byte[] material = "synthetic-portable"u8.ToArray();
        var recipients = new ChangingRecipientList(material);
        using var codec = new PayloadBoundary { DeviceRecipientId = Guid.NewGuid() };
        using ProfileSealedSnapshot result = await ProfileArtifactComposer.SealAsync(
            input, codec, Guid.NewGuid(), recipients).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(result.Reference.PortableRecoveryConfigured).IsTrue();
        await Assert.That(codec.PortableCount).IsEqualTo(1);
        await Assert.That(codec.PortableMaterial).IsEqualTo("synthetic-portable");
        await Assert.That(codec.BorrowedRecipient.Length > 0 &&
            codec.BorrowedRecipient.Span.IndexOfAnyExcept((byte)0) == -1).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(material)).IsEqualTo("synthetic-portable");
    }

    [Test]
    public async Task InvalidCombinedAnswersCannotReachSealingBoundary()
    {
        Definition source = Definition(Properties, required: ["token"]);
        Definition target = Definition("""
            {"token":{"type":"string","minLength":5,"x-configurator":{"sensitivity":"secret"}},
             "endpoint":{"type":"string","x-configurator":{"sensitivity":"public"}}}
            """, 2, ["token"]);
        using UnlockedProfile profile = Profile(source, $$"""{"token":"{{Hidden}}"}""");
        using var input = new ProfileCompositionInput(profile, target, Answers("{}"));
        using var codec = new PayloadBoundary();
        await Assert.That(async () => await ProfileArtifactComposer.SealAsync(input, codec, Guid.NewGuid(),
            new ReadOnlyMemory<byte>[] { "synthetic-portable"u8.ToArray() }).ConfigureAwait(continueOnCapturedContext: false)).Throws<DefinitionException>();
        await Assert.That(codec.Entered.Task.IsCompleted).IsFalse();
    }

    /// <summary>Exercises payload/lifetime at the external codec boundary, not cryptography or container interoperability.</summary>
    private sealed class PayloadBoundary : IProfileContainerCodec, IDisposable
    {
        internal PayloadBoundary(bool gated = false)
        {
            if (!gated) Release.SetResult();
        }

        public Guid? DeviceRecipientId { get; init; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal byte[] Ciphertext { get; } = [1, 2, 3, 4];
        internal ReadOnlyMemory<byte> BorrowedPayload { get; private set; }
        internal UnlockedProfile? Admitted { get; private set; }
        internal string? SourceLocator { get; private set; }
        internal string? EnvironmentContext { get; private set; }
        internal int PortableCount { get; private set; }
        internal string? PortableMaterial { get; private set; }
        internal ReadOnlyMemory<byte> BorrowedRecipient { get; private set; }

        public async ValueTask<byte[]> SealAsync(ReadOnlyMemory<byte> payload,
            IReadOnlyList<ReadOnlyMemory<byte>> recipientMaterials, CancellationToken cancellationToken = default)
        {
            BorrowedPayload = payload;
            PortableCount = recipientMaterials.Count;
            if (PortableCount > 0)
            {
                BorrowedRecipient = recipientMaterials[0];
                PortableMaterial = Encoding.UTF8.GetString(BorrowedRecipient.Span);
            }
            Admitted = ProfilePayloadCodec.Admit(payload);
            using JsonDocument document = JsonDocument.Parse(payload);
            SourceLocator = document.RootElement.GetProperty("definitionSource").GetString();
            EnvironmentContext = document.RootElement.GetProperty("environmentContext").GetString();
            Entered.SetResult();
            await Release.Task.ConfigureAwait(continueOnCapturedContext: false);
            return Ciphertext;
        }

        public ValueTask<UnlockedProfile> OpenAsync(ReadOnlyMemory<byte> container, int recipientIndex,
            ReadOnlyMemory<byte> passphraseUtf8, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() => Admitted?.Dispose();
    }

    private sealed class ChangingRecipientList(ReadOnlyMemory<byte> material) : IReadOnlyList<ReadOnlyMemory<byte>>
    {
        private int _countReads;
        public int Count => Interlocked.Increment(ref _countReads) == 1 ? 1 : 0;
        public ReadOnlyMemory<byte> this[int index] => index == 0 ? material : throw new ArgumentOutOfRangeException(nameof(index));
        public IEnumerator<ReadOnlyMemory<byte>> GetEnumerator()
        {
            for (int index = 0; index < Count; index++) yield return this[index];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
