namespace Configurator.Architecture.Tests;

internal sealed partial class BuildInputCaptureTests
{
    [Test]
    [Arguments("_RunILLink", "ILLinkRunning", "", true)]
    [Arguments("OtherTarget", "ILLinkRunning", "", false)]
    [Arguments("_RunILLink", "ILLinkOptimizedAssemblies", "", false)]
    [Arguments("_RunILLink", "ILLinkRunning", "FormatArguments=\"synthetic\"", false)]
    public async Task SdkInformationBindsOnlyTheLinkerProgressDiagnostic(
        string target, string resource, string extra, bool admitted)
    {
        using var fixture = new Fixture();
        fixture.Write(relative: "main.csproj", text: $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Target Name="{{target}}">
                <NETSdkInformation ResourceName="{{resource}}" {{extra}} />
              </Target>
            </Project>
            """);
        var result = await fixture.Capture(project: "main.csproj", target: target).ConfigureAwait(continueOnCapturedContext: true);
        if (!admitted)
        {
            await Assert.That(result.ExitCode).IsNotEqualTo(0);
            await Assert.That(result.Output).Contains("CAPTURE_SDK_INFORMATION_UNADMITTED");
            await Assert.That(File.Exists(fixture.Record)).IsFalse();
            return;
        }

        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.Output);
        var verified = await ReleaseTestPaths.Run("dotnet", Tool, "--verify", fixture.Session).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(verified.ExitCode).IsEqualTo(0).Because(verified.Output);
    }
}
