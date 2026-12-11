namespace Configurator.Architecture.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;

public sealed class DependencyDirectionTests
{
    [Test]
    public async Task CoreFriendsMatchTheReviewedAssemblyList()
    {
        await AssertReviewedFriends(typeof(ArtifactDigest).Assembly, [
            "Configurator.Artifacts",
            "Configurator.Artifacts.Tests",
            "Configurator.Core.Tests"
        ]);
    }

    [Test]
    public async Task PresentationGrantsInternalAccessOnlyToItsOwningTestAssembly()
    {
        await AssertReviewedFriends(typeof(PresentationWorkspace).Assembly, ["Configurator.Presentation.Tests"]);
    }

    [Test]
    public async Task ArtifactsFriendsMatchTheReviewedAssemblyList()
    {
        await AssertReviewedFriends(typeof(ProtectedArtifactWriter).Assembly, [
            "Configurator.Artifacts.Tests",
            "Configurator.Cli",
            "Configurator.Cli.Tests"
        ]);
    }

    [Test]
    [Arguments("Configurator.Cli")]
    [Arguments("Configurator.Terminal")]
    [Arguments("Configurator.Desktop")]
    [Arguments("Configurator.Browser")]
    public async Task FriendGuardRejectsProductClients(string client)
    {
        await Assert.That(HasExactFriends(["Configurator.Presentation.Tests", client], ["Configurator.Presentation.Tests"]))
            .IsFalse();
    }

    [Test]
    [Arguments(0)]
    [Arguments(2)]
    public async Task FriendGuardRequiresEachReviewedGrantExactlyOnce(int copies)
    {
        await Assert.That(HasExactFriends(Enumerable.Repeat("Configurator.Presentation.Tests", copies),
            ["Configurator.Presentation.Tests"])).IsFalse();
    }

    private static async Task AssertReviewedFriends(Assembly assembly, string[] expected)
    {
        string[] actual = assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName).ToArray();
        await Assert.That(HasExactFriends(actual, expected)).IsTrue()
            .Because($"{assembly.GetName().Name} grants access to [{string.Join(", ", actual)}]; reviewed grants: [{string.Join(", ", expected)}]");
    }

    private static bool HasExactFriends(IEnumerable<string> actual, IEnumerable<string> expected) =>
        actual.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal);
}
