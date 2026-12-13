namespace Configurator.Browser.Interop.Files;

using System.Security.Cryptography;
using Configurator.Browser.Profiles;
using Configurator.Core;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

/// <summary>Coordinates bounded local profile transfers with the editor's admitted session.</summary>
internal sealed class BrowserProfileFiles(BrowserProfileVaultSession session)
{
    private DefinitionFormModel Form => session.Form;

    internal async Task OpenAsync(
        ProfileWorkerAuthority captured,
        IBrowserFile vaultFile,
        ReadOnlyMemory<byte> passphraseUtf8)
    {
        ArgumentNullException.ThrowIfNull(vaultFile);
        if (!session.CanStart(captured, needsConsent: true)) return;
        byte[] credential = passphraseUtf8.ToArray();
        try
        {
            await session.RunAsync(captured, needsConsent: true, async token =>
            {
                if (Form.BrowserProfile is not null) return;
                byte[] container = [];
                try
                {
                    container = await ReadFileAsync(vaultFile, token).ConfigureAwait(continueOnCapturedContext: true);
                    if (!session.IsCurrent(captured) || token.IsCancellationRequested) return;
                    ProfileWorkerReply opened = await session.Worker.OpenAsync(container, session.RecipientIndex, credential,
                        candidate => AdmitIdentity(captured, candidate), token).ConfigureAwait(continueOnCapturedContext: true);
                    await PlanAndAdoptAsync(captured, opened, token).ConfigureAwait(continueOnCapturedContext: true);
                }
                catch
                {
                    // Containment reason: Retire workers before propagating a failed profile open so no partially adopted profile remains usable.
                    session.RetireWorkers();
                    throw;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(container);
                }
            }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credential);
        }
    }

    private async Task PlanAndAdoptAsync(ProfileWorkerAuthority captured, ProfileWorkerReply opened, CancellationToken token)
    {
        if (!session.IsCurrent(captured) || token.IsCancellationRequested) return;
        if (opened.Status != "ok" || opened.PublicValues is not { } publicValues ||
            !Enum.TryParse(opened.Mode, out ProfileProtectionMode mode))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        ProfileWorkerReply plan = await session.Worker.PlanAsync(opened.ProfileReference, session.Profiles.Target, token).ConfigureAwait(continueOnCapturedContext: true);
        if (!session.IsCurrent(captured) || token.IsCancellationRequested) return;
        session.Adopting = true;
        try
        {
            if (!session.Profiles.AdoptBrowserProfile(captured.AnswerRevision, opened.ProfileReference, mode,
                publicValues, opened.RetainedPaths.Select(DefinitionPath.Parse).ToArray(),
                retire: session.RetireWorkers, discardOutput: session.DiscardWorkerOutput))
                throw new ProfileException(ProfileFailureCode.ModeRestricted);
        }
        finally { session.Adopting = false; }
        session.Fields = plan.Fields;
        ++session.FileKey;
        session.Status = "ProfileOpened";
        ++session.HeadingFocusGeneration;
    }

    private bool AdmitIdentity(ProfileWorkerAuthority captured, ProfileWorkerReply candidate)
    {
        if (!session.IsCurrent(captured) || candidate.FamilyId != session.Profiles.Target.FamilyId ||
            !ArtifactDigest.TryParse(candidate.DefinitionDigest, out ArtifactDigest digest))
            return false;
        session.Registry.AdmitHistoricalIdentity(candidate.FamilyId, candidate.DefinitionRevision, digest);
        return true;
    }

    internal async Task SaveAsync(
        ProfileWorkerAuthority captured,
        IReadOnlyList<ReadOnlyMemory<byte>> passphrasesUtf8,
        IReadOnlyList<ReadOnlyMemory<byte>> confirmationsUtf8)
    {
        ArgumentNullException.ThrowIfNull(passphrasesUtf8);
        ArgumentNullException.ThrowIfNull(confirmationsUtf8);
        if (!session.CanStart(captured, needsConsent: true)) return;

        var materials = new List<byte[]>(passphrasesUtf8.Count);
        var confirmations = new List<byte[]>(confirmationsUtf8.Count);
        try
        {
            foreach (ReadOnlyMemory<byte> item in passphrasesUtf8)
                materials.Add(item.ToArray());
            foreach (ReadOnlyMemory<byte> item in confirmationsUtf8)
                confirmations.Add(item.ToArray());

            await session.RunAsync(captured, needsConsent: true,
                token => SaveSnapshotAsync(captured, materials: materials, confirmations: confirmations, token))
                .ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            foreach (byte[] bytes in materials) CryptographicOperations.ZeroMemory(bytes);
            foreach (byte[] bytes in confirmations) CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private async Task SaveSnapshotAsync(ProfileWorkerAuthority captured, List<byte[]> materials, List<byte[]> confirmations,
        CancellationToken token)
    {
        if (!CanSave()) return;
        if (materials.Count >= 2 && CryptographicOperations.FixedTimeEquals(left: materials[0], right: materials[1]))
            throw new ProfileException(ProfileFailureCode.InvalidPassphrase);

        ReadOnlyMemory<byte>[] recipients = materials.Select(bytes => (ReadOnlyMemory<byte>)bytes).ToArray();
        ReadOnlyMemory<byte>[] confirmed = confirmations.Select(bytes => (ReadOnlyMemory<byte>)bytes).ToArray();
        ProfileWorkerReply reply = Form.BrowserProfile is { } profile
            ? await session.Worker.SealAsync(profile.Reference, session.Profiles.Target, Form.Snapshot(), Guid.NewGuid(),
                passphrases: recipients, confirmations: confirmed, cancellationToken: token).ConfigureAwait(continueOnCapturedContext: true)
            : await session.Worker.CreateAsync(session.Profiles.Target, Form.Snapshot(), session.Mode, profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(),
                definitionSource: "browser-catalogue", environmentContext: "browser-workspace", passphrases: recipients, confirmations: confirmed, token).ConfigureAwait(continueOnCapturedContext: true);
        RecordRecovery(captured, reply, materials.Count);
    }

    private bool CanSave() => !Form.HasInputErrors && !Form.HasAnswerBudgetError &&
        (!Form.RequiresBrowserProfileComposition || Form.BrowserProfile is not null);

    private void RecordRecovery(ProfileWorkerAuthority captured, ProfileWorkerReply reply, int recipientCount)
    {
        if (!session.IsCurrent(captured) || reply.Status != "ok" ||
            !ArtifactDigest.TryParse(reply.CiphertextDigest, out ArtifactDigest digest))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        session.RecoveryReference = new(profileId: reply.ProfileId, snapshotId: reply.SnapshotId, digest, null, portableRecoveryConfigured: true);
        session.RecoveryIndex = recipientCount >= 2 ? 1 : 0;
        session.Status = "ProfileSavedUnverified";
    }

    internal async Task RecoverAsync(
        ProfileWorkerAuthority captured,
        IBrowserFile recoveryFile,
        ReadOnlyMemory<byte> passphraseUtf8)
    {
        ArgumentNullException.ThrowIfNull(recoveryFile);
        if (!session.CanStart(captured, needsConsent: true)) return;
        byte[] credential = passphraseUtf8.ToArray();
        try
        {
            await session.RunAsync(captured, needsConsent: true, async token =>
            {
                if (session.RecoveryReference is not { } trusted) return;
                byte[] container = [];
                try
                {
                    container = await ReadFileAsync(recoveryFile, token).ConfigureAwait(continueOnCapturedContext: true);
                    if (!session.IsCurrent(captured) || token.IsCancellationRequested) return;
                    using var recovery = new ProfileWorkerClient(
                        session.Javascript as IJSInProcessRuntime ?? throw new ProfileException(ProfileFailureCode.ModeRestricted),
                        session.CaptureAuthority);
                    session.RecoveryWorker = recovery;
                    ProfileWorkerReply result = await recovery.VerifyRecoveryAsync(trusted, container,
                        session.RecoveryIndex, credential, token).ConfigureAwait(continueOnCapturedContext: true);
                    if (session.IsCurrent(captured))
                    {
                        session.Status = result.Status == "verified-for-snapshot"
                            ? "ProfileRecoveryVerified"
                            : "ProfileRejected";
                    }
                }
                finally
                {
                    session.RecoveryWorker = null;
                    CryptographicOperations.ZeroMemory(container);
                    if (session.IsCurrent(captured)) ++session.FileKey;
                }
            }).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credential);
        }
    }

    internal Task CompareAsync(ProfileWorkerAuthority captured, IBrowserFile comparisonFile)
    {
        ArgumentNullException.ThrowIfNull(comparisonFile);
        return session.RunAsync(captured, needsConsent: false, async token =>
        {
            byte[] bytes = await ReadFileAsync(comparisonFile, token).ConfigureAwait(continueOnCapturedContext: true);
            try
            {
                if (!session.IsCurrent(captured) || token.IsCancellationRequested) return;
                CompareBaselineSnapshot baseline = CompareBaselineCodec.ParseJson(bytes);
                session.Registry.AdmitHistoricalIdentity(baseline.FamilyId, baseline.DefinitionRevision, baseline.DefinitionDigest);
                Definition? source = session.Registry.Current.Definitions.FirstOrDefault(definition =>
                    definition.FamilyId == baseline.FamilyId && definition.Revision == baseline.DefinitionRevision &&
                    definition.Digest == baseline.DefinitionDigest);
                CompareBaselineSnapshot current = CompareBaselineCodec.Create(session.Profiles.Target, Form.Snapshot(),
                    profileId: baseline.ProfileId, snapshotId: Guid.NewGuid(), "browser-workspace");
                ProfileUpgradePlan comparison = ProfileUpgradePlanner.Compare(before: baseline, after: current, source: source,
                    target: session.Profiles.Target, "browser-workspace");
                if (!session.IsCurrent(captured)) return;
                session.Fields = comparison.Fields.Select(field =>
                    new ProfileWorkerField(Path: field.FieldPath, Eligibility: field.Eligibility.ToString(), Comparison: field.Comparison.ToString())).ToArray();
                session.Status = "ProfileComparisonReady";
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        });
    }

    internal Task SaveComparisonAsync(ProfileWorkerAuthority captured) => session.RunAsync(captured, needsConsent: false, async token =>
    {
        token.ThrowIfCancellationRequested();
        CompareBaselineSnapshot baseline = CompareBaselineCodec.Create(session.Profiles.Target, Form.Snapshot(),
            profileId: Guid.NewGuid(), snapshotId: Guid.NewGuid(), "browser-workspace");
        byte[] bytes = CompareBaselineCodec.Serialize(baseline);
        try
        {
            var export = new BrowserArtifactExport(session.Javascript, () => session.IsCurrent(captured));
            await using var lifetime = export.ConfigureAwait(continueOnCapturedContext: true);
            session.ComparisonExport = export;
            export.SetOutput(bytes, token);
            bool downloaded = await export.DownloadAsync(fileName: "configuration.cfgcompare.json", mediaType: "application/json").ConfigureAwait(continueOnCapturedContext: true);
            if (session.IsCurrent(captured)) session.Status = downloaded ? "ProfileComparisonDownloaded" : "ProfileRejected";
        }
        finally
        {
            session.ComparisonExport = null;
            CryptographicOperations.ZeroMemory(bytes);
        }
    });

    private static async Task<byte[]> ReadFileAsync(IBrowserFile file, CancellationToken token)
    {
        if (file.Size is <= 0 or > ProfileContainerPolicy.MaximumContainerBytes)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        byte[] bytes = new byte[checked((int)file.Size)];
        try
        {
            Stream stream = file.OpenReadStream(ProfileContainerPolicy.MaximumContainerBytes, token);
            await using var lifetime = stream.ConfigureAwait(continueOnCapturedContext: true);
            await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(continueOnCapturedContext: true);
            return bytes;
        }
        catch
        {
            // Containment reason: Wipe a partially read profile container before propagating the read failure.
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }
}
