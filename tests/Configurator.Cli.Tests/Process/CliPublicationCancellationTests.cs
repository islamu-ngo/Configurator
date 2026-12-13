using System.Text.Json;
using Configurator.Artifacts;
using Configurator.Core;

namespace Configurator.Cli.Tests;

internal sealed class CliPublicationCancellationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LostCommitResponseDoesNotMarkUntouchedDestinationsUnknown(bool bundle)
    {
        using var cancellation = new CancellationTokenSource();
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        var writer = new CliProgram.SystemWriter(output, new CancelDuringCommit(cancellation));
        string[] selection = bundle ? ["--artifact", "yaml"] : [];
        string[] arguments = ["artifact", bundle ? "bundle-create" : "create", "--definition", "definition.json",
            "--artifact", "config", .. selection, "--input", "answers.json", "--output", "synthetic-output", "--machine"];
        var io = new CliIo(new CliFixture(), output: writer, error: new CliProgram.SystemWriter(error),
            CliFixture.RejectingAuthoringFiles, maximumOutputBytes: 65_536, maximumBytes: 4 * 1024 * 1024);
        CliExitCode exit = await new CliApplication().RunAsync(new(arguments, CliMode.Machine, io), cancellation.Token)
            .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Io);
        await Assert.That(error.Length).IsEqualTo(0);
        byte[] receipt = output.ToArray();
        await Assert.That(CliMachineContractVerifier.Validate(receipt)).IsEmpty();
        using JsonDocument document = JsonDocument.Parse(receipt);
        JsonElement artifacts = document.RootElement.GetProperty("artifacts");
        await Assert.That(artifacts[0].GetProperty("writeStatus").GetString()).IsEqualTo("unknown");
        await Assert.That(artifacts[0].GetProperty("installation").GetString()).IsEqualTo("unknown");
        if (bundle)
        {
            await Assert.That(artifacts[1].GetProperty("writeStatus").GetString()).IsEqualTo("not-attempted");
            await Assert.That(artifacts[1].GetProperty("installation").GetString()).IsEqualTo("not-attempted");
        }
    }

    private sealed class CancelDuringCommit(CancellationTokenSource cancellation) : IProtectedArtifactWriter
    {
        public bool IsAvailable => true;

        public Task<ProtectedArtifactPreparation> PrepareAsync(ArtifactKind kind, string targetPath,
            ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProtectedArtifactPreparation(async (token, _) =>
            {
                await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);
                throw new OperationCanceledException(token);
            }, static () => { }));
    }
}
