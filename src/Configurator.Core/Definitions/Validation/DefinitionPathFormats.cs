namespace Configurator.Core.Definitions;

internal static class DefinitionPathFormats
{
    internal static bool UnixPath(string value) => value.Length is > 0 and <= 4096 && value[0] == '/'
        && (value.Length == 1 || Segments(value.AsSpan(start: 1, length: value[^1] == '/' ? value.Length - 2 : value.Length - 1), allowDot: false));

    internal static bool RelativePath(string value) => value.Length is > 0 and <= 4096 && value[0] != '/'
        && !(value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':')
        && Segments(value.AsSpan(start: 0, length: value[^1] == '/' && value.Length > 1 ? value.Length - 1 : value.Length), allowDot: true);

    private static bool Segments(ReadOnlySpan<char> path, bool allowDot)
    {
        int start = 0;
        for (int index = 0; index <= path.Length; index++)
        {
            if (index < path.Length && path[index] != '/')
            {
                if (char.IsControl(path[index]) || path[index] == '\\') return false;
                continue;
            }
            if (!ValidSegment(path[start..index], allowDot && start == 0)) return false;
            start = index + 1;
        }
        return true;
    }

    private static bool ValidSegment(ReadOnlySpan<char> segment, bool allowDot) =>
        !segment.IsEmpty && segment is not ".." && (segment is not "." || allowDot);

    /// <summary>OCI distribution reference: optional registry host, lowercase repository path, tag and digest.</summary>
    internal static bool OciImage(string value)
    {
        if (value.Length is 0 or > 4096) return false;
        int at = value.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0 && !Digest(value[(at + 1)..])) return false;
        string repository = at < 0 ? value : value[..at];
        int tag = repository.LastIndexOf(':');
        if (tag > repository.LastIndexOf('/'))
        {
            if (!Tag(repository[(tag + 1)..])) return false;
            repository = repository[..tag];
        }
        return Repository(repository);
    }

    private static bool Digest(string digest)
    {
        int colon = digest.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && digest[..colon].All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character)
            || character is '+' or '.' or '_' or '-')
            && digest.Length - colon - 1 >= 32 && digest[(colon + 1)..].All(char.IsAsciiHexDigitLower);
    }

    private static bool Tag(string label) => label.Length is > 0 and <= 128
        && (char.IsAsciiLetterOrDigit(label[0]) || label[0] == '_')
        && label.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-');

    private static bool Repository(string repository)
    {
        string[] components = repository.Split('/');
        if (components.Length == 1 || !IsRegistry(components[0])) return components.All(Component);
        return ValidRegistry(components[0]) && components.Skip(1).All(Component);
    }

    private static bool IsRegistry(string first) => first.Contains('.', StringComparison.Ordinal)
        || first.Contains(':', StringComparison.Ordinal) || first == "localhost";

    private static bool ValidRegistry(string registry)
    {
        int port = registry.IndexOf(':', StringComparison.Ordinal);
        if (port >= 0 && !DefinitionNetworkFormats.Port(registry.AsSpan(port + 1))) return false;
        return DefinitionNetworkFormats.Hostname(port < 0 ? registry : registry[..port]);
    }

    private static bool Component(string component)
    {
        if (component.Length == 0 || !LowerOrDigit(component[0]) || !LowerOrDigit(component[^1])) return false;
        for (int index = 1; index < component.Length; index++)
        {
            char character = component[index];
            if (LowerOrDigit(character)) continue;
            if (character is not ('.' or '_' or '-')) return false;
            bool repeated = character is '_' or '-' && component[index - 1] == character;
            if (!repeated && !char.IsAsciiLetterOrDigit(component[index - 1])) return false;
        }
        return true;
    }

    private static bool LowerOrDigit(char character) => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character);
}
