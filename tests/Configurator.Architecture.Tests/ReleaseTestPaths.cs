using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Configurator.Architecture.Tests;

internal static class ReleaseTestPaths
{
    internal static string Root { get; } = FindRoot();
    internal static string PackageRoot => Environment.GetEnvironmentVariable("CONFIGURATOR_PACKAGE_ROOT")
        ?? Path.Combine(path1: Root, path2: "artifacts/configurator");
    internal static string NativeCliRid => RuntimeInformation.RuntimeIdentifier;
    internal static string NativeCliPackage => Path.Combine(path1: PackageRoot, path2: "cli", path3: NativeCliRid);
    internal static string CliExecutableName => OperatingSystem.IsWindows() ? "islamu-configurator.exe" : "islamu-configurator";
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal const string WorkspaceStylesDirectory = "_content/Configurator.Browser.Workspace/";

    internal static string WorkspaceStylesheet(string webRoot)
    {
        string directory = Path.Combine(path1: webRoot, path2: WorkspaceStylesDirectory);
        string path = Directory.EnumerateFiles(path: directory, searchPattern: "*.bundle.scp.css").Single();
        string file = Path.GetFileName(path);
        if (!Regex.IsMatch(input: file, pattern: @"\AConfigurator\.Browser\.Workspace\.[a-z0-9]{10}\.bundle\.scp\.css\z"))
            throw new InvalidDataException("Expected a fingerprinted Browser.Workspace stylesheet.");
        return WorkspaceStylesDirectory + file;
    }

    internal static string ProductDirectory(string owner) => owner == "Browser.Workspace"
        ? "src/Configurator.Browser/Workspace" : $"src/Configurator.{owner}";

    internal static async Task<string> ProductAssemblyAsync(string owner)
    {
        if (owner != "Browser.Worker")
            return Path.Combine(path1: Root, path2: $"{ProductDirectory(owner)}/bin/Release/net10.0/Configurator.{owner}.dll");

        var browser = await Run("dotnet", "msbuild",
            "src/Configurator.Browser/Configurator.Browser.csproj", "-nologo", "-verbosity:quiet",
            "-p:Configuration=Release", "-getProperty:ConfiguratorProfileWorkerArtifactsPath").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(browser.ExitCode).IsEqualTo(0).Because(browser.Output);
        var worker = await Run("dotnet", "msbuild",
            "src/Configurator.Browser.Worker/Configurator.Browser.Worker.csproj", "-nologo", "-verbosity:quiet",
            "-p:Configuration=Release", "-p:UseArtifactsOutput=true",
            "-p:ArtifactsPath=" + browser.Output.Trim(), "-getProperty:TargetPath").ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(worker.ExitCode).IsEqualTo(0).Because(worker.Output);
        return worker.Output.Trim();
    }

    internal static async Task<(int ExitCode, string Output)> Run(string executable, params string[] arguments)
    {
        var result = await RunInDirectory(workingDirectory: Root, executable: executable, arguments).ConfigureAwait(continueOnCapturedContext: true);
        return (result.ExitCode, result.Output + result.StandardError);
    }

    internal static async Task<(int ExitCode, string Output, string StandardError)> RunInDirectory(
        string workingDirectory, string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        process.Start();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var cleanupDeadline = new CancellationTokenSource();
        try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(continueOnCapturedContext: true); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            cleanupDeadline.CancelAfter(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanupDeadline.Token).ConfigureAwait(continueOnCapturedContext: true);
            throw;
        }
        return (process.ExitCode, await output.ConfigureAwait(continueOnCapturedContext: true), await error.ConfigureAwait(continueOnCapturedContext: true));
    }

    private static string FindRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(path1: current.FullName, path2: "Configurator.slnx"))) current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Configurator root not found.");
    }
}
