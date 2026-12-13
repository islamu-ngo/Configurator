namespace Configurator.Core.Definitions;

using System.Globalization;
using Configurator.Core.Composition;

/// <summary>A bounded, ordinal JSON Pointer. Diagnostic text deliberately omits its potentially private tokens.</summary>
public sealed record DefinitionPath
{
    private static readonly DefinitionPath s_empty = new("", []);

    private readonly string? _jsonPointer;
    private readonly int _hashCode;

    private DefinitionPath(string? jsonPointer, string[] segments)
    {
        _jsonPointer = jsonPointer;
        Segments = Array.AsReadOnly(segments);
        var hash = new HashCode();
        foreach (string segment in segments) hash.Add(segment, StringComparer.Ordinal);
        _hashCode = hash.ToHashCode();
    }

    public static DefinitionPath Parse(string jsonPointer)
    {
        ArgumentNullException.ThrowIfNull(jsonPointer);
        DefinitionProfile.ValidateScalar(jsonPointer);
        if (jsonPointer.Length == 0) return s_empty;
        if (jsonPointer[0] != '/') throw new DefinitionException(DefinitionDiagnosticCodes.PathInvalid);
        string[] segments = jsonPointer[1..].Split('/');
        if (segments.Length > CompositionLimits.DefaultNestingDepth)
            throw new DefinitionException(DefinitionDiagnosticCodes.PathLimit);
        for (int index = 0; index < segments.Length; index++)
        {
            string token = segments[index];
            for (int position = 0; position < token.Length; position++)
                if (token[position] == '~' && (++position >= token.Length || token[position] is not ('0' or '1')))
                    throw new DefinitionException(DefinitionDiagnosticCodes.PathInvalid);
            segments[index] = token.Replace(oldValue: "~1", newValue: "/", StringComparison.Ordinal)
                .Replace(oldValue: "~0", newValue: "~", StringComparison.Ordinal);
        }
        return new(jsonPointer, segments);
    }

    public static DefinitionPath FromSegments(IEnumerable<string> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments is IReadOnlyList<string> list)
        {
            if (list.Count == 0) return s_empty;
            if (list.Count > CompositionLimits.DefaultNestingDepth)
                throw new DefinitionException(DefinitionDiagnosticCodes.PathLimit);
            string[] copy = new string[list.Count];
            int totalCharacters = 0;
            for (int index = 0; index < list.Count; index++)
            {
                string segment = list[index];
                totalCharacters = CountPointerCharacters(segment, totalCharacters);
                copy[index] = segment;
            }
            return new(null, copy);
        }

        var snapshot = new List<string>();
        int characters = 0;
        foreach (string segment in segments)
        {
            if (snapshot.Count == CompositionLimits.DefaultNestingDepth)
                throw new DefinitionException(DefinitionDiagnosticCodes.PathLimit);
            characters = CountPointerCharacters(segment, characters);
            snapshot.Add(segment);
        }
        return snapshot.Count == 0 ? s_empty : new(null, snapshot.ToArray());
    }

    private static int CountPointerCharacters(string segment, int characters)
    {
        ArgumentNullException.ThrowIfNull(segment);
        DefinitionProfile.ValidateScalar(segment);
        characters += segment.Length + 1;
        foreach (char character in segment)
            if (character is '~' or '/') characters++;
        if (characters > CompositionLimits.DefaultScalarCharacters)
            throw new DefinitionException(DefinitionDiagnosticCodes.PathLimit);
        return characters;
    }

    public IReadOnlyList<string> Segments { get; }
    public string ToPointer()
    {
        if (_jsonPointer is not null) return _jsonPointer;
        if (Segments.Count == 0) return "";
        if (Segments.Count == 1 && !Segments[0].Contains('~', StringComparison.Ordinal) &&
            !Segments[0].Contains('/', StringComparison.Ordinal))
            return "/" + Segments[0];
        return "/" + string.Join("/", Segments.Select(segment => segment.Replace(oldValue: "~", newValue: "~0", StringComparison.Ordinal)
            .Replace(oldValue: "/", newValue: "~1", StringComparison.Ordinal)));
    }

    public bool TryGetArrayIndex(int segment, out int index)
    {
        index = 0;
        if (segment < 0 || segment >= Segments.Count) return false;
        string token = Segments[segment];
        return token.Length > 0 && (token.Length == 1 || token[0] != '0')
            && token.All(char.IsAsciiDigit)
            && int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>Includes the path itself and its descendants. The empty path includes the whole document.</summary>
    public bool IsPrefixOf(DefinitionPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Segments.Count > path.Segments.Count) return false;
        for (int index = 0; index < Segments.Count; index++)
            if (!string.Equals(a: Segments[index], b: path.Segments[index], StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>True when either path contains the other, including equality.</summary>
    public bool Overlaps(DefinitionPath other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Segments.Count <= other.Segments.Count ? IsPrefixOf(other) : other.IsPrefixOf(this);
    }

    public bool Equals(DefinitionPath? other)
    {
        if (ReferenceEquals(objA: this, objB: other)) return true;
        if (other is null || _hashCode != other._hashCode || Segments.Count != other.Segments.Count) return false;
        return IsPrefixOf(other);
    }
    public override int GetHashCode() => _hashCode;
    public override string ToString() => nameof(DefinitionPath);
}
