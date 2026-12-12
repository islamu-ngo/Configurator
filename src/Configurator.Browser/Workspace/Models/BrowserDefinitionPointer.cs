namespace Configurator.Browser.Models;

using System.Net;
using Configurator.Core;
using Configurator.Presentation.Intake;

/// <summary>Public launch metadata only; answers never belong in a source pointer.</summary>
internal sealed record BrowserDefinitionPointer
{
    public required Uri Source { get; init; }
    public required string? Digest { get; init; }
    public required string? AppVersion { get; init; }
    public required string? Entry { get; init; }
    public required string? Locale { get; init; }

    public static BrowserDefinitionPointer Parse(string fragment, string query = "")
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (query.Length != 0 || fragment.Length > 4096) throw new BrowserLaunchException("source-invalid");
        if (fragment.StartsWith('#')) fragment = fragment[1..];
        var values = BrowserLaunchParameters.ReadFragment(fragment);
        if (!values.TryGetValue("src", out string? source)
            || !Uri.TryCreate(source, UriKind.Absolute, out Uri? uri)) throw new BrowserLaunchException("source-invalid");
        ValidateSource(uri);
        string? digest = values.GetValueOrDefault("digest");
        if (digest is not null)
        {
            if (!ArtifactDigest.TryParse(digest, out ArtifactDigest parsed)) throw new BrowserLaunchException("digest-invalid");
            digest = parsed.Value;
        }
        return new()
        {
            Source = uri,
            Digest = digest,
            AppVersion = values.GetValueOrDefault("appVersion"),
            Entry = values.GetValueOrDefault("entry"),
            Locale = values.GetValueOrDefault("locale")
        };
    }

    internal static void ValidateSource(Uri source)
    {
        if (!source.IsAbsoluteUri || source.Scheme != Uri.UriSchemeHttps || source.UserInfo.Length != 0
            || source.Query.Length != 0 || source.Fragment.Length != 0 || source.AbsoluteUri.Length > 2048)
            throw new BrowserLaunchException("source-invalid");
        ValidateHost(source.IdnHost.TrimEnd('.').Trim('[', ']'));
    }

    private static void ValidateHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) throw new BrowserLaunchException("source-invalid");
        if (IPAddress.TryParse(host, out IPAddress? address))
        {
            if (!PublicRemoteEndpointPolicy.IsPublicAddress(address)) throw new BrowserLaunchException("source-invalid");
        }
        else if (!host.Contains('.', StringComparison.Ordinal)) throw new BrowserLaunchException("source-invalid");
    }
}
