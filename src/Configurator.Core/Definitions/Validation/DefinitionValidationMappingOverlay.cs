namespace Configurator.Core.Definitions;

using System.Collections;
using System.Text.Json;
using Configurator.Core.Secrets;

internal sealed class DefinitionValidationMappingOverlay(JsonElement original)
{
    private Dictionary<string, (bool Present, JsonElement Value)>? _changes;
    private JsonElement? _materialized;

    internal bool TryGet(string name, out JsonElement value)
    {
        if (_changes is not null && _changes.TryGetValue(name, out (bool Present, JsonElement Value) changed))
        {
            value = changed.Value;
            return changed.Present;
        }
        return original.TryGetProperty(name, out value);
    }

    internal bool ContainsKey(string name) => TryGet(name, out _);

    internal void Remove(string name)
    {
        if (!TryGet(name, out _)) return;
        (_changes ??= new Dictionary<string, (bool Present, JsonElement Value)>(StringComparer.Ordinal))[name] = (false, default);
        _materialized = null;
    }

    internal void Set(string name, JsonElement value)
    {
        (_changes ??= new Dictionary<string, (bool Present, JsonElement Value)>(StringComparer.Ordinal))[name] = (true, value);
        _materialized = null;
    }

    internal JsonElement Materialize()
    {
        if (_changes is null) return original;
        if (_materialized is { } cached) return cached;
        using var buffer = new ZeroingByteBufferWriter();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in original.EnumerateObject())
            {
                if (_changes.TryGetValue(property.Name, out (bool Present, JsonElement Value) changed))
                {
                    written.Add(property.Name);
                    if (!changed.Present) continue;
                    writer.WritePropertyName(property.Name);
                    changed.Value.WriteTo(writer);
                }
                else
                {
                    writer.WritePropertyName(property.Name);
                    property.Value.WriteTo(writer);
                }
            }
            foreach ((string name, (bool Present, JsonElement Value) changed) in _changes)
            {
                if (!changed.Present || !written.Add(name)) continue;
                writer.WritePropertyName(name);
                changed.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        JsonElement cloned = document.RootElement.Clone();
        _materialized = cloned;
        return cloned;
    }

    internal IReadOnlyDictionary<string, JsonElement> AsDictionary() => new JsonElementMappingView(this);

    private List<KeyValuePair<string, JsonElement>> EnumerateEntries()
    {
        JsonElement current = Materialize();
        var entries = new List<KeyValuePair<string, JsonElement>>();
        foreach (JsonProperty property in current.EnumerateObject())
            entries.Add(new KeyValuePair<string, JsonElement>(property.Name, property.Value));
        return entries;
    }

    private sealed class JsonElementMappingView(DefinitionValidationMappingOverlay state) : IReadOnlyDictionary<string, JsonElement>
    {
        public JsonElement this[string key] => state.TryGet(key, out JsonElement value)
            ? value : throw new KeyNotFoundException();
        public IEnumerable<string> Keys => state.EnumerateEntries().Select(entry => entry.Key);
        public IEnumerable<JsonElement> Values => state.EnumerateEntries().Select(entry => entry.Value);
        public int Count => state.EnumerateEntries().Count;
        public bool ContainsKey(string key) => state.ContainsKey(key);
        public bool TryGetValue(string key, out JsonElement value) => state.TryGet(key, out value);
        public IEnumerator<KeyValuePair<string, JsonElement>> GetEnumerator() => state.EnumerateEntries().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
