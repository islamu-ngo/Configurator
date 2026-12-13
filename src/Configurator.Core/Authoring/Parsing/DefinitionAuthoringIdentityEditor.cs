namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

/// <summary>Patches only machine identity scalar tokens in an admitted source, preserving all other bytes.</summary>
public static class DefinitionAuthoringIdentityEditor
{
    public static byte[] UpdateRevision(ReadOnlyMemory<byte> bytes, bool yaml, long revision)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value: revision, other: 1);
        return Edit(bytes, yaml, member: "revision", replacement: revision.ToString(CultureInfo.InvariantCulture));
    }

    public static byte[] Fork(ReadOnlyMemory<byte> bytes, bool yaml, Guid familyId)
    {
        if (familyId == Guid.Empty) throw new ArgumentException(message: "A nonempty identity is required.", paramName: nameof(familyId));
        byte[] changed = Edit(bytes, yaml, member: "familyId", replacement: familyId.ToString("D"));
        return UpdateRevision(changed, yaml, 1);
    }

    /// <summary>Edits only the retained root token. The result is a draft until the entire revised plan compiles.</summary>
    internal static ImmutableArray<byte> ReviseRoot(AuthoringProjectPlan plan, long revision)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value: revision, other: 1);
        if (plan.Sources.IsDefaultOrEmpty || plan.Sources[0] is not
            { Ordinal: 0, Kind: AuthoringProjectKind.Json or AuthoringProjectKind.Yaml, Body: not null } root)
            throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringIdentitySpan);
        return [.. PatchToken(root.Bytes.ToArray(), root.Kind == AuthoringProjectKind.Yaml, member: "revision",
            replacement: revision.ToString(CultureInfo.InvariantCulture))];
    }

    private static byte[] Edit(ReadOnlyMemory<byte> bytes, bool yaml, string member, string replacement)
    {
        byte[] original = bytes.ToArray();
        DefinitionAuthoringDocument document = yaml ? DefinitionAuthoringCodec.ParseYaml(original) : DefinitionAuthoringCodec.ParseJson(original);
        _ = DefinitionAuthoringCompiler.Compile(document);
        byte[] changed = PatchToken(original, yaml, member: member, replacement: replacement);
        _ = DefinitionAuthoringCompiler.Compile(yaml ? DefinitionAuthoringCodec.ParseYaml(changed) : DefinitionAuthoringCodec.ParseJson(changed));
        return changed;
    }

    private static byte[] PatchToken(byte[] original, bool yaml, string member, string replacement)
    {
        byte[] changed;
        if (yaml)
        {
            string source = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(original);
            (int start, int end, ScalarStyle style) = YamlSpan(source: source, member: member);
            string token = member == "familyId"
                ? style == ScalarStyle.SingleQuoted ? "'" + replacement + "'" : JsonSerializer.Serialize(replacement)
                : replacement;
            changed = Encoding.UTF8.GetBytes(string.Concat(
                str0: source.AsSpan(start: 0, length: start), str1: token, str2: source.AsSpan(end)));
        }
        else
        {
            int bom = original.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
            (int start, int end) = JsonSpan(original.AsSpan(bom), member);
            byte[] token = Encoding.UTF8.GetBytes(member == "familyId" ? JsonSerializer.Serialize(replacement) : replacement);
            changed = new byte[original.Length - (end - start) + token.Length];
            original.AsSpan(start: 0, length: start + bom).CopyTo(changed);
            token.CopyTo(changed.AsSpan(start + bom));
            original.AsSpan(end + bom).CopyTo(changed.AsSpan(start + bom + token.Length));
        }
        return changed;
    }

    private static (int Start, int End) JsonSpan(ReadOnlySpan<byte> bytes, string member)
    {
        var reader = new Utf8JsonReader(bytes);
        bool identity = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
                identity = reader.ValueTextEquals("identity");
            if (identity && reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 2 && reader.ValueTextEquals(member))
            {
                if (!reader.Read()) break;
                return (checked((int)reader.TokenStartIndex), checked((int)reader.BytesConsumed));
            }
        }
        throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringIdentitySpan);
    }

    private static (int Start, int End, ScalarStyle Style) YamlSpan(string source, string member)
    {
        int bom = source.Length > 0 && source[0] == '\uFEFF' ? 1 : 0;
        using var textReader = new StringReader(source[bom..]);
        var parser = new Parser(textReader);
        return FindIdentityValue(parser, member, bom);
    }

    private static (int Start, int End, ScalarStyle Style) FindIdentityValue(Parser parser, string member, int bom)
    {
        int depth = 0;
        var position = new IdentityPosition(member);
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case MappingStart:
                case SequenceStart:
                    depth++;
                    break;
                case MappingEnd:
                case SequenceEnd:
                    depth--;
                    position.EndContainer(depth);
                    break;
                case Scalar scalar when position.VisitScalar(scalar, depth):
                    return (checked((int)scalar.Start.Index + bom), checked((int)scalar.End.Index + bom), scalar.Style);
            }
        }
        throw new DefinitionException(DefinitionDiagnosticCodes.AuthoringIdentitySpan);
    }

    private sealed class IdentityPosition(string member)
    {
        private bool _identity;
        private bool _identityKey = true;
        private bool _selected;
        private bool _rootKey = true;

        internal void EndContainer(int depth)
        {
            if (depth == 1) _rootKey = true;
        }

        internal bool VisitScalar(Scalar scalar, int depth)
        {
            if (depth == 1)
            {
                if (_rootKey) _identity = scalar.Value == "identity";
                _rootKey = !_rootKey;
            }
            else if (depth == 2 && _identity)
            {
                if (_identityKey) _selected = scalar.Value == member;
                else if (_selected) return true;
                _identityKey = !_identityKey;
            }
            return false;
        }
    }
}
