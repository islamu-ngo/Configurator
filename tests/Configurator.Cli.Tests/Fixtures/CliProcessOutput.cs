namespace Configurator.Cli.Tests;

internal static class CliProcessOutput
{
    // Each concurrent pipe read owns its destination until copying completes, even on timeout.
    internal static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
        return buffer.ToArray();
    }
}
