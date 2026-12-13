namespace Configurator.Cli.Tests;

using System.Text;
using System.Text.Json;

internal sealed class CliFailurePrivacyTests
{
    [Test]
    [Arguments("--machine", false)]
    [Arguments("--machine", true)]
    [Arguments("--text", false)]
    [Arguments("--text", true)]
    public async Task HostCapabilityFailureNeverPublishesRawExceptionDetails(string mode, bool ioFailure)
    {
        const string privateValue = "synthetic-private-exception-value";
        const string privatePath = "/synthetic-private-directory/candidate.json";
        string message = $"{privateValue}: {privatePath}";
        var fixture = new CliFixture();
        var application = new CliApplication(isProtectedWriterAvailable: () =>
        {
            throw ioFailure ? new IOException(message) : new InvalidOperationException(message);
        });

        CliExitCode exit = await fixture.RunAsync(application, "info", mode).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(ioFailure ? CliExitCode.Io : CliExitCode.Internal);
        string stdout = Encoding.UTF8.GetString(fixture.StandardOutput);
        string stderr = Encoding.UTF8.GetString(fixture.StandardError);
        await Assert.That(stdout + stderr).DoesNotContain(privateValue);
        await Assert.That(stdout + stderr).DoesNotContain(privatePath);
        await Assert.That(stdout + stderr).DoesNotContain(ioFailure ? nameof(IOException) : nameof(InvalidOperationException));
        if (mode == "--machine")
        {
            using JsonDocument result = JsonDocument.Parse(stdout);
            await Assert.That(result.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString())
                .IsEqualTo(ioFailure ? "io-failed" : "internal-failed");
            await Assert.That(stderr).IsEmpty();
        }
        else
        {
            await Assert.That(stdout).IsEmpty();
            await Assert.That(stderr).IsNotEmpty();
        }
    }
}
