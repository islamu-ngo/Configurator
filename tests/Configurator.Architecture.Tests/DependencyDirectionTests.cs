namespace Configurator.Architecture.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using Configurator.Core;
using Configurator.Presentation;

public sealed class DependencyDirectionTests
{
    [Test]
    public async Task CoreFriendsMatchTheReviewedAssemblyList()
    {
        string[] friends = typeof(ArtifactDigest).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .ToArray();

        await Assert.That(friends).IsEquivalentTo([
            "Configurator.Artifacts",
            "Configurator.Artifacts.Tests",
            "Configurator.Core.Tests"
        ]);
    }

    [Test]
    public async Task PresentationGrantsInternalAccessOnlyToItsOwningTestAssembly()
    {
        string[] friends = typeof(PresentationWorkspace).Assembly
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .ToArray();

        await Assert.That(NonTestFriends(friends)).IsEmpty();
    }

    [Test]
    [Arguments("Configurator.Cli")]
    [Arguments("Configurator.Terminal")]
    [Arguments("Configurator.Desktop")]
    [Arguments("Configurator.Browser")]
    public async Task FriendGuardRejectsProductClients(string client)
    {
        await Assert.That(NonTestFriends(["Configurator.Presentation.Tests", client]))
            .IsEquivalentTo([client]);
    }

    private static string[] NonTestFriends(IEnumerable<string> friends) =>
        friends.Where(name => name != "Configurator.Presentation.Tests").ToArray();
}
