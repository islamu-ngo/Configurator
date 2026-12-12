namespace Configurator.Core.Profiles;

using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Configurator.Core.Composition;
using Configurator.Core.Definitions;

/// <summary>Normalizes retirement requests to root omissions without materializing retained answers as a snapshot.</summary>
internal sealed class ProfileRetirement
{
    private readonly HashSet<string> _roots = new(StringComparer.Ordinal);
    private readonly bool _retireAll;

    internal ProfileRetirement(IReadOnlyCollection<DefinitionPath> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) throw new ProfileException(ProfileFailureCode.InvalidPayload);
        if (paths.Count > CompositionLimits.DefaultSequenceEntries)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        int count = 0;
        foreach (DefinitionPath path in paths)
        {
            if (++count > CompositionLimits.DefaultSequenceEntries)
                throw new ProfileException(ProfileFailureCode.LimitExceeded);
            if (path is null) throw new ProfileException(ProfileFailureCode.InvalidPayload);
            if (path.Segments.Count == 0) _retireAll = true;
            else _roots.Add(path.Segments[0]);
        }
        if (count == 0) throw new ProfileException(ProfileFailureCode.InvalidPayload);
    }

    private HashSet<DefinitionPath> CollectOmissions(DefinitionNode configuration, JsonElement answers, JsonElement values)
    {
        if (_roots.Any(root => !configuration.Properties.ContainsKey(root) &&
            !values.TryGetProperty(root, out _)))
            throw new ProfileException(ProfileFailureCode.InvalidPayload);
        var omissions = new HashSet<DefinitionPath>();
        if (answers.TryGetProperty("omitted", out JsonElement omitted))
            foreach (JsonElement item in omitted.EnumerateArray())
                omissions.Add(DefinitionPath.Parse(item.GetString()!));
        if (_retireAll)
        {
            _roots.UnionWith(configuration.Properties.Keys);
            _roots.UnionWith(values.EnumerateObject().Select(property => property.Name));
            _roots.UnionWith(omissions.Where(path => path.Segments.Count != 0).Select(path => path.Segments[0]));
        }
        omissions.RemoveWhere(path => path.Segments.Count != 0 && _roots.Contains(path.Segments[0]));
        foreach (string root in _roots)
            omissions.Add(DefinitionPath.FromSegments([root]));
        if (omissions.Count > CompositionLimits.DefaultSequenceEntries)
            throw new ProfileException(ProfileFailureCode.LimitExceeded);
        return omissions;
    }

    internal byte[] Serialize(JsonElement payload, DefinitionNode configuration)
    {
        JsonElement answers = payload.GetProperty("answers");
        JsonElement values = answers.GetProperty("values");
        HashSet<DefinitionPath> omissions = CollectOmissions(configuration, answers: answers, values: values);
        var buffer = new ArrayBufferWriter<byte>(ProfileContainerPolicy.MaximumPayloadBytes);
        try
        {
            Write(payload: payload, values: values, omissions, buffer);
            if (buffer.WrittenCount > ProfileContainerPolicy.MaximumPayloadBytes)
                throw new ProfileException(ProfileFailureCode.LimitExceeded);
            return buffer.WrittenSpan.ToArray();
        }
        finally { buffer.Clear(); }
    }

    private void Write(JsonElement payload, JsonElement values, HashSet<DefinitionPath> omissions, ArrayBufferWriter<byte> buffer)
    {
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in payload.EnumerateObject())
            {
                if (!property.NameEquals("answers"))
                {
                    property.WriteTo(writer);
                    continue;
                }
                writer.WritePropertyName("answers");
                writer.Flush();
                int answerStart = buffer.WrittenCount;
                writer.WriteStartObject();
                writer.WriteString(propertyName: "answerContractVersion", value: AnswerSnapshotCodec.ContractVersion);
                writer.WriteStartObject("values");
                foreach (JsonProperty value in values.EnumerateObject())
                    if (!_roots.Contains(value.Name)) value.WriteTo(writer);
                writer.WriteEndObject();
                writer.WriteStartArray("omitted");
                foreach (DefinitionPath path in omissions.OrderBy(path => path.ToPointer(), StringComparer.Ordinal))
                    writer.WriteStringValue(path.ToPointer());
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.Flush();
                // Enforce the answer budget without publishing an ordinary retained-value AnswerSnapshot.
                byte[] canonicalAnswers = DefinitionProfile.CanonicalizeJson(buffer.WrittenMemory[answerStart..]);
                CryptographicOperations.ZeroMemory(canonicalAnswers);
            }
            writer.WriteEndObject();
        }
    }
}
