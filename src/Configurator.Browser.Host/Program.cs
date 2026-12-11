namespace Configurator.Browser.Host;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--healthcheck"])
            return await HealthCheckProbe.RunAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: false);

        WebApplication app = BrowserHostApplication.Create(args);
        await using (app.ConfigureAwait(continueOnCapturedContext: false))
        {
            await app.RunAsync().ConfigureAwait(continueOnCapturedContext: false);
        }
        return 0;
    }
}
