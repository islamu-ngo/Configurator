namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public sealed partial class DefinitionFormModel
{

    /// <summary>Adds one literal map key without replacing an entry or exceeding the admitted bound.</summary>
    public bool AddMapEntry(IReadOnlyList<string> path, string key) => AddMapEntry(DataPath(path), key);
    public bool AddMapEntry(DefinitionPath path, string key) => _lifetime.CollectionCommands.AddMapEntry(path, key);
    public bool SupplyObject(IReadOnlyList<string> path) => SupplyObject(DataPath(path));
    public bool SupplyObject(DefinitionPath path) => _lifetime.CollectionCommands.SupplyObject(path);
    public bool SupplyList(IReadOnlyList<string> path) => SupplyList(DataPath(path));
    public bool SupplyList(DefinitionPath path) => _lifetime.CollectionCommands.SupplyList(path);
    public bool AddListItem(IReadOnlyList<string> path) => AddListItem(DataPath(path));
    public bool AddListItem(DefinitionPath path) => _lifetime.CollectionCommands.AddListItem(path);
    public bool RemoveListItem(IReadOnlyList<string> path, int index) => RemoveListItem(DataPath(path), index);
    public bool RemoveListItem(DefinitionPath path, int index) => _lifetime.CollectionCommands.RemoveListItem(path, index);

    private sealed class CollectionCommands(FormLifetime lifetime)
    {
        internal bool AddMapEntry(DefinitionPath path, string key)
        {
            ArgumentNullException.ThrowIfNull(path);
            ArgumentNullException.ThrowIfNull(key);
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionAddMapEntry", locale: lifetime.Form.Locale)))
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                DefinitionPath entryPath;
                try { entryPath = DefinitionPath.FromSegments([.. path.Segments, key]); }
                catch (DefinitionException) { return false; }
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.AdditionalProperties is not { } entry || node.Schema.Properties.ContainsKey(key)) return false;
                JsonElement? current = lifetime.RootEdits.ReadEditorValue(path);
                if (current is { ValueKind: JsonValueKind.Object } mapping &&
                    (mapping.TryGetProperty(key, out _) || mapping.EnumerateObject().Count() >= DefinitionContainerEdit.MaximumMapEntries(node.Schema))) return false;
                JsonElement initial = entry.Type switch
                {
                    DefinitionNodeType.Text => JsonSerializer.SerializeToElement(""),
                    DefinitionNodeType.Boolean => JsonSerializer.SerializeToElement(value: false),
                    DefinitionNodeType.WholeNumber or DefinitionNodeType.Number => JsonSerializer.SerializeToElement(0),
                    DefinitionNodeType.Sequence => JsonSerializer.SerializeToElement(Array.Empty<object>()),
                    _ => JsonSerializer.SerializeToElement(new Dictionary<string, object>())
                };
                return lifetime.Form.SetValue(entryPath, initial);
            }
        }

        internal bool SupplyObject(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.Type != DefinitionNodeType.Mapping) return false;
                if (lifetime.RootEdits.ReadEditorValue(path) is { ValueKind: JsonValueKind.Object }) return true;
                return lifetime.Form.SetValue(path, DefinitionCollectionItem.CreateObject(node.Schema));
            }
        }

        internal bool SupplyList(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.Type != DefinitionNodeType.Sequence) return false;
                if (lifetime.RootEdits.ReadEditorValue(path) is { ValueKind: JsonValueKind.Array }) return true;
                return lifetime.Form.SetValue(path, JsonSerializer.SerializeToElement(Array.Empty<object>()));
            }
        }

        internal bool AddListItem(DefinitionPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionAddItem", locale: lifetime.Form.Locale)))
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Form.TryEditorMetadata(path, out DefinitionFormIndex.Node node, out _) ||
                    node.Schema.Type != DefinitionNodeType.Sequence) return false;
                JsonArray items = lifetime.RootEdits.ReadEditorValue(path) is { ValueKind: JsonValueKind.Array } value
                    ? JsonNode.Parse(value.GetRawText())!.AsArray() : [];
                int maximum = node.Metadata.TryGetProperty("maxItems", out JsonElement limit) ? limit.GetInt32() : 4096;
                if (items.Count >= maximum) return false;
                DefinitionAnswerOrigin[] origins = Enumerable.Range(start: 0, count: items.Count)
                    .Select(index => lifetime.Form.AnswerOrigin(DefinitionPath.FromSegments([.. path.Segments,
                        index.ToString(System.Globalization.CultureInfo.InvariantCulture)]))).ToArray();
                lifetime.EditorStateQueries.RecordMaterializedOrigins(path);
                DefinitionNode item = node.Schema.Items!;
                items.Add(item.Type switch
                {
                    DefinitionNodeType.Mapping => new JsonObject(),
                    DefinitionNodeType.Sequence => new JsonArray(),
                    DefinitionNodeType.Text => JsonValue.Create(string.Empty),
                    DefinitionNodeType.Boolean => JsonValue.Create(value: false),
                    _ => JsonValue.Create(0)
                });
                if (!lifetime.RootEdits.ApplyEditorValue(path, JsonSerializer.SerializeToElement(items), clearDrafts: false)) return false;
                lifetime.EditorStateQueries.RetainRowOrigins(path, origins);
                DefinitionPath addedPath = DefinitionPath.FromSegments([.. path.Segments,
                    origins.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                if (lifetime.Form.TryOrdinaryRootPath(addedPath.Segments, out string[] ordinary))
                    lifetime.Form.Fields[lifetime.Index!.FieldPosition(ordinary[0])].RecordOrigin(ordinary, DefinitionAnswerOrigin.Explicit);
                else lifetime.RootEdits.RecordRootOrigin(addedPath.Segments, DefinitionAnswerOrigin.Explicit);
                return true;
            }
        }

        internal bool RemoveListItem(DefinitionPath path, int index)
        {
            ArgumentNullException.ThrowIfNull(path);
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionRemoveItem", locale: lifetime.Form.Locale)))
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.RootEdits.ReadEditorValue(path) is not { ValueKind: JsonValueKind.Array } value ||
                    index < 0 || index >= value.GetArrayLength()) return false;
                JsonArray items = JsonNode.Parse(value.GetRawText())!.AsArray();
                DefinitionAnswerOrigin[] origins = Enumerable.Range(start: 0, count: items.Count)
                    .Select(row => lifetime.Form.AnswerOrigin(DefinitionPath.FromSegments([.. path.Segments,
                        row.ToString(System.Globalization.CultureInfo.InvariantCulture)]))).ToArray();
                var removal = new DefinitionRowRemoval(path.Segments, index);
                List<DefinitionPath> omissions = removal.RetainedOmissions(lifetime.Omitted);
                lifetime.EditorStateQueries.RecordMaterializedOrigins(path);
                string identity = lifetime.Form.GetEditorIdentity(path);
                string removedIdentity = identity + "-row-" +
                    lifetime.Editing.RowIdentity(identity, count: items.Count, index: index).ToString(System.Globalization.CultureInfo.InvariantCulture);
                items.RemoveAt(index);
                if (!lifetime.RootEdits.ApplyEditorValue(path, JsonSerializer.SerializeToElement(items), clearDrafts: false, omissions)) return false;
                lifetime.EditorStateQueries.RetainRowOrigins(path, origins);
                lifetime.Editing.RemoveRow(identity, index, removedIdentity);
                lifetime.View.ClearEditorExpansion(removedIdentity, includeSelf: true);
                lifetime.View.ClearPromotions(removedIdentity);
                if (lifetime.Form.TryOrdinaryRootPath(path.Segments, out string[] ordinary))
                    lifetime.Form.Fields[lifetime.Index!.FieldPosition(ordinary[0])].RemoveItemDrafts(ordinary, index);
                else removal.RemoveDrafts(lifetime.Editing.RootInput);
                lifetime.Omitted.Clear();
                lifetime.Omitted.UnionWith(omissions);
                return true;
            }
        }
    }
}
