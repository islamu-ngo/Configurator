namespace Configurator.Architecture.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;

internal sealed class DependencyDirectionTests
{
    [Test]
    public async Task CoreFriendsMatchTheReviewedAssemblyList()
    {
        await AssertReviewedFriends(typeof(ArtifactDigest).Assembly, [
            "Configurator.Artifacts",
            "Configurator.Artifacts.Tests",
            "Configurator.Core.Tests"
        ]).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task PresentationGrantsInternalAccessOnlyToItsOwningTestAssembly()
    {
        await AssertReviewedFriends(typeof(PresentationWorkspace).Assembly, ["Configurator.Presentation.Tests"]).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task ArtifactsFriendsMatchTheReviewedAssemblyList()
    {
        await AssertReviewedFriends(typeof(ProtectedArtifactWriter).Assembly, [
            "Configurator.Artifacts.Tests",
            "Configurator.Cli",
            "Configurator.Cli.Tests"
        ]).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("Cli")]
    [Arguments("Terminal")]
    [Arguments("Desktop")]
    [Arguments("Browser")]
    [Arguments("Browser.Workspace")]
    [Arguments("Browser.Host")]
    [Arguments("Browser.Worker")]
    [Arguments("Catalog.Embedded")]
    public async Task ClientFriendsMatchTheReviewedAssemblyList(string owner)
    {
        string[] expected = owner switch
        {
            "Cli" => ["Configurator.Cli.Tests", "Configurator.Architecture.Tests",
                "Configurator.CommandSchemaGenerator", "Configurator.RatchetGenerator"],
            "Terminal" => ["Configurator.Terminal.Tests"],
            "Browser.Workspace" => ["Configurator.Browser.Tests"],
            "Catalog.Embedded" => ["Configurator.Catalog.Embedded.Tests"],
            "Desktop" => ["Configurator.Desktop.Tests", "Configurator.Desktop.NativeHost"],
            "Browser" or "Browser.Host" or "Browser.Worker" => [],
            _ => throw new ArgumentOutOfRangeException(nameof(owner))
        };
        string path = await ReleaseTestPaths.ProductAssemblyAsync(owner).ConfigureAwait(continueOnCapturedContext: true);
        Assembly assembly = Assembly.LoadFile(path);
        await Assert.That(assembly.GetName().Name).IsEqualTo($"Configurator.{owner}");
        await AssertReviewedFriends(assembly, expected).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments("Configurator.Cli")]
    [Arguments("Configurator.Terminal")]
    [Arguments("Configurator.Desktop")]
    [Arguments("Configurator.Browser")]
    [Arguments("Configurator.Browser.Workspace")]
    public async Task FriendGuardRejectsProductClients(string client)
    {
        await Assert.That(HasExactFriends(actual: ["Configurator.Presentation.Tests", client], expected: ["Configurator.Presentation.Tests"]))
            .IsFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(2)]
    public async Task FriendGuardRequiresEachReviewedGrantExactlyOnce(int copies)
    {
        await Assert.That(HasExactFriends(actual: Enumerable.Repeat("Configurator.Presentation.Tests", copies),
            expected: ["Configurator.Presentation.Tests"])).IsFalse();
    }

    private static async Task AssertReviewedFriends(Assembly assembly, string[] expected)
    {
        string[] actual = assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName).ToArray();
        await Assert.That(HasExactFriends(actual: actual, expected: expected)).IsTrue()
            .Because($"{assembly.GetName().Name} grants access to [{string.Join(", ", actual)}]; reviewed grants: [{string.Join(", ", expected)}]");
    }

    private static bool HasExactFriends(IEnumerable<string> actual, IEnumerable<string> expected) =>
        actual.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal);
}
