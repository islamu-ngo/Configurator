namespace Configurator.Artifacts.Tests;

using System.Security.Cryptography;
using Configurator.Core;

internal sealed class ProtectedArtifactContractTests
{
    [Test]
    public async Task RestrictedAndUnknownBytesNeverReachPublicStreams()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(64);
        foreach (ArtifactKind kind in new[]
        {
            ArtifactKind.Environment, ArtifactKind.Configuration,
            ArtifactKind.OperatorIdentity, ArtifactKind.Unknown, (ArtifactKind)999
        })
        {
            using var output = new MemoryStream();
            await Assert.That(() => ProtectedArtifactWriter.WritePublic(output, kind, bytes)).Throws<IOException>();
            await Assert.That(output.Length).IsEqualTo(0);
        }
        using var publicOutput = new MemoryStream();
        ProtectedArtifactWriter.WritePublic(publicOutput, ArtifactKind.PublicCatalogue, bytes);
        await Assert.That(publicOutput.ToArray()).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task ResultFactoriesRejectFictionalWrittenRefusals()
    {
        await Assert.That(() => ProtectedArtifactCommitResult.NotInstalled(ProtectedArtifactStatus.Written))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => ProtectedArtifactCommitResult.NotInstalled((ProtectedArtifactStatus)999))
            .Throws<ArgumentOutOfRangeException>();
        ProtectedArtifactCommitResult result = ProtectedArtifactCommitResult.InstalledVerified().WithCleanupFailure();
        await Assert.That(result.InstallationEstablished).IsTrue();
        await Assert.That(result.VerificationSucceeded).IsTrue();
        await Assert.That(result.CleanupFailed).IsTrue();
        await Assert.That(result.Succeeded).IsFalse();
    }
}
