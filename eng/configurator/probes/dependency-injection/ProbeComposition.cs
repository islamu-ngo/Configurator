namespace Configurator.DependencyProbes.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

internal static class ProbeComposition
{
    private static int Main()
    {
        var services = new ServiceCollection();
        services.AddTransient(static _ => new ProbeService());
        using ServiceProvider provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<ProbeService>();
        var second = provider.GetRequiredService<ProbeService>();
        return ReferenceEquals(objA: first, objB: second) ? 1 : 0;
    }
}

internal sealed class ProbeService;
