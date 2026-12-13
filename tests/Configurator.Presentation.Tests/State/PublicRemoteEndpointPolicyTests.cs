namespace Configurator.Presentation.Tests.Intake;

using System.Net;
using Configurator.Presentation.Intake;

internal sealed class PublicRemoteEndpointPolicyTests
{
    [Test]
    [Arguments("https://public.example/definition.json", true)]
    [Arguments("https://server.internal./definition.json", false)]
    [Arguments("https://127.0.0.1./definition.json", false)]
    [Arguments("https://public.example/definition.json?secret=synthetic", false)]
    [Arguments("https://public.example/definition.json#selection", false)]
    [Arguments("https://user@public.example/definition.json", false)]
    public async Task PublicLinksExcludePrivateHostsAndCredentials(string address, bool admitted)
    {
        await Assert.That(PublicRemoteEndpointPolicy.TryValidatePublicHttpsUri(address, out Uri? endpoint)).IsEqualTo(admitted);
        await Assert.That(endpoint is not null).IsEqualTo(admitted);
    }

    [Test]
    [Arguments("93.184.216.34", true)]
    [Arguments("::ffff:127.0.0.1", false)]
    [Arguments("169.254.169.254", false)]
    [Arguments("2001:db8::1", false)]
    [Arguments("2606:4700:4700::1111", true)]
    public async Task OnlyPublicAddressesAreAdmitted(string address, bool admitted) =>
        await Assert.That(PublicRemoteEndpointPolicy.IsPublicAddress(IPAddress.Parse(address))).IsEqualTo(admitted);
}
