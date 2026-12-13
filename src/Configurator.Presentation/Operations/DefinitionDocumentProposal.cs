namespace Configurator.Presentation;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using static DefinitionDocumentEditing;

/// <summary>Parses and validates edits against a detached snapshot before creating a consumable candidate.</summary>
internal sealed class DefinitionDocumentProposal(PreparationDefinition definition, DefinitionDocumentSession session,
    AnswerSnapshot original)
{
    private readonly JsonObject _values = new(original.Values.Select(pair =>
        KeyValuePair.Create(pair.Key, JsonNode.Parse(pair.Value.GetRawText()))));
    private readonly HashSet<DefinitionPath> _omitted = original.Omitted.ToHashSet();
    private readonly Dictionary<DefinitionPath, JsonElement?> _supplied = [];
    private readonly HashSet<DefinitionPath> _suppressions = [];
    private readonly List<DefinitionDocumentChange> _changes = [];
    private readonly HashSet<int> _changedFields = [];
    private readonly HashSet<string> _retiredRows = new(StringComparer.Ordinal);

    internal DefinitionDocumentParseResult Parse(long generation, DefinitionAcceptedEditingState state,
        ReadOnlyMemory<byte> source, DefinitionDocumentApplyMode mode, CancellationToken cancellationToken) =>
        ReadSource(source, mode, cancellationToken) ?? ApplyChanges(generation, state, cancellationToken);

    private DefinitionDocumentParseResult? ReadSource(ReadOnlyMemory<byte> source, DefinitionDocumentApplyMode mode,
        CancellationToken cancellationToken) =>
        session.Representation == DefinitionDocumentRepresentation.Canonical
            ? ReadCanonical(source) : ReadEnvironment(source, mode, cancellationToken);

    private DefinitionDocumentParseResult ApplyChanges(long generation, DefinitionAcceptedEditingState state,
        CancellationToken cancellationToken)
    {
        foreach ((DefinitionPath path, JsonElement? value) in _supplied)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ApplyChange(path, value))
                return DefinitionDocumentParseResult.Reject("document-omission-conflict");
        }
        AnswerSnapshot replacement = new(original.InputRevision, Values(_values), _omitted);
        return Validate(replacement, cancellationToken) ?? CreateCandidate(generation, state, replacement, cancellationToken);
    }

    private DefinitionDocumentParseResult? ReadCanonical(ReadOnlyMemory<byte> source)
    {
        AnswerSnapshot parsed = AnswerSnapshotCodec.ParseJson(source);
        if (session.Scope.Any(path => path.Segments.Count == 0) &&
            !PublicSuppliedValues(definition.Configuration, JsonSerializer.SerializeToElement(parsed.Values)))
            return DefinitionDocumentParseResult.Reject("document-out-of-scope");
        foreach ((string name, JsonElement value) in parsed.Values)
            if (!InScope(DefinitionPath.FromSegments([name]), value))
                return DefinitionDocumentParseResult.Reject("document-out-of-scope");
        foreach (DefinitionPath path in parsed.Omitted)
            if (!session.Scope.Any(scope => scope.IsPrefixOf(path)))
                return DefinitionDocumentParseResult.Reject("document-out-of-scope");
        foreach (DefinitionPath path in session.Scope)
            _supplied.Add(path, TryRead(parsed.Values, path, out JsonElement value) ? value : null);
        _suppressions.UnionWith(parsed.Omitted);
        return null;
    }

    private bool InScope(DefinitionPath path, JsonElement value) =>
        session.Scope.Any(scope => scope.IsPrefixOf(path))
        || session.Scope.Any(scope => path.IsPrefixOf(scope)) && value.ValueKind == JsonValueKind.Object
            && value.EnumerateObject().All(member => InScope(
                DefinitionPath.FromSegments([.. path.Segments, member.Name]), member.Value));

    private DefinitionDocumentParseResult? ReadEnvironment(ReadOnlyMemory<byte> source,
        DefinitionDocumentApplyMode mode, CancellationToken cancellationToken)
    {
        DotenvParseResult parsed = session.EnvironmentScope!.EnvironmentDialect is { } dialect
            ? DotenvCodec.Parse(source, dialect, DotenvPurpose.EditableValues, cancellationToken)
            : DotenvCodec.Parse(source, DotenvPurpose.EditableValues, cancellationToken);
        if (!parsed.Succeeded)
            return new(null, parsed.Diagnostics.Select((item, index) => new DefinitionDocumentDiagnostic(
                item.Code, Line: parsed.DiagnosticLocations[index].Line, Column: parsed.DiagnosticLocations[index].Column)),
                parsed.DiagnosticsTruncated);
        return ConvertEntries(parsed, mode, cancellationToken);
    }

    private DefinitionDocumentParseResult? ConvertEntries(DotenvParseResult parsed, DefinitionDocumentApplyMode mode,
        CancellationToken cancellationToken)
    {
        var diagnostics = new List<DefinitionDocumentDiagnostic>();
        var mappings = session.EnvironmentScope!.Mappings.ToDictionary(item => item.Key, StringComparer.Ordinal);
        IReadOnlyList<DotenvEntry> entries = parsed.Document!.Entries;
        IReadOnlyDictionary<string, JsonElement> converted = session.EnvironmentScope.ConvertValues(
            entries.Select(entry => KeyValuePair.Create(entry.Key, entry.Value!)), cancellationToken);
        for (int index = 0; index < entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DotenvEntry entry = entries[index];
            JsonElement value = default;
            string? code = !mappings.TryGetValue(entry.Key, out DefinitionEditableMapping? mapping)
                ? "document-key-not-editable"
                : !converted.TryGetValue(entry.Key, out value)
                    ? "document-value-invalid" : null;
            if (code is not null)
            {
                if (diagnostics.Count <= 100)
                    diagnostics.Add(new(code, Line: parsed.EntryLocations[index].Line, Column: parsed.EntryLocations[index].Column));
            }
            else
            {
                _supplied.Add(mapping!.Path, value);
            }
        }
        if (diagnostics.Count != 0) return new(null, diagnostics);
        if (mode == DefinitionDocumentApplyMode.ReplaceRepresentedScope)
            foreach (DefinitionPath path in session.Scope.Where(path => !_supplied.ContainsKey(path)))
            {
                _supplied.Add(path, null);
                _suppressions.Add(path);
            }
        return null;
    }

    private bool ApplyChange(DefinitionPath path, JsonElement? value)
    {
        bool hadValue = TryRead(original.Values, path, out JsonElement before);
        DefinitionPath[] beforeOmissions = _omitted.Where(item => path.IsPrefixOf(item)).ToArray();
        DefinitionPath[] afterOmissions = _suppressions.Where(item => path.IsPrefixOf(item)).ToArray();
        bool valueChanged = ValueChanged(hadValue, before, value);
        if (!valueChanged && beforeOmissions.ToHashSet().SetEquals(afterOmissions)) return true;
        // An unrepresented ancestor suppression cannot be silently removed by a child edit.
        if (_omitted.Any(item => item != path && item.IsPrefixOf(path)))
            return false;
        Set(_values, path, value);
        _omitted.ExceptWith(beforeOmissions);
        _omitted.UnionWith(afterOmissions);
        DefinitionDocumentChangeKind kind = value.HasValue ? DefinitionDocumentChangeKind.Set
            : afterOmissions.Contains(path) ? DefinitionDocumentChangeKind.Omit : DefinitionDocumentChangeKind.Reset;
        _changes.Add(new(path, kind));
        TrackChangedRows(path, before: hadValue ? before : null, after: value);
        return true;
    }

    private static bool ValueChanged(bool hadValue, JsonElement before, JsonElement? after) =>
        hadValue != after.HasValue || hadValue && after is { } next && !JsonElement.DeepEquals(element1: before, element2: next);

    private void TrackChangedRows(DefinitionPath path, JsonElement? before, JsonElement? after)
    {
        if (path.Segments.Count == 0)
        {
            foreach (int index in Enumerable.Range(start: 0, count: definition.Fields.Count)) _changedFields.Add(index);
            _retiredRows.Add("root-" + session.ViewIdentity);
            foreach (FieldDefinition field in definition.Fields)
                RetireChangedRows(before: Member(before, field.Name), after: Member(after, field.Name),
                    "field-" + session.ViewIdentity + "-" +
                        Convert.ToHexString(Encoding.UTF8.GetBytes(field.Id.ToString())), []);
        }
        else
        {
            int fieldIndex = definition.Fields.ToList().FindIndex(field => field.Name == path.Segments[0]);
            if (fieldIndex >= 0)
            {
                _changedFields.Add(fieldIndex);
                RetireChangedRows(before: before, after: after,
                    "field-" + session.ViewIdentity + "-" +
                        Convert.ToHexString(Encoding.UTF8.GetBytes(definition.Fields[fieldIndex].Id.ToString())),
                    path.Segments.Skip(1).ToArray());
            }
        }
    }

    private DefinitionDocumentParseResult? Validate(AnswerSnapshot replacement, CancellationToken cancellationToken)
    {
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition, replacement, cancellationToken);
        // Core owns shape, constraints and requiredness. Missing required values remain Review work.
        // Ignore unrelated existing errors, but never accept invalid supplied content in this document.
        if (HasInvalidRepresentedValues(definition, session.Scope, validation))
            return DefinitionDocumentParseResult.Reject("document-value-invalid");
        foreach ((DefinitionPath path, JsonElement? value) in _supplied)
            if (value is { } actual && !RetainsSuppliedChange(actual,
                effective: validation.TryGetEffectiveValue(path, out JsonElement effective) ? effective : null,
                previous: TryRead(original.Values, path, out JsonElement previous) ? previous : null))
                return DefinitionDocumentParseResult.Reject("document-value-inactive");
        return null;
    }

    private DefinitionDocumentParseResult CreateCandidate(long generation, DefinitionAcceptedEditingState state,
        AnswerSnapshot replacement, CancellationToken cancellationToken)
    {
        for (int index = 0; index < definition.Fields.Count; index++)
        {
            if (!_changedFields.Contains(index)) continue;
            DefinitionFieldState field = state.Inputs[index];
            JsonElement? next = replacement.Values.TryGetValue(definition.Fields[index].Name, out JsonElement value) ? value : null;
            UpdateOrigins(field, [definition.Fields[index].Id.ToString()], before: field.Value, after: next);
            field.Value = next;
            field.Text = field.Value is { } typed ? Display(typed) : string.Empty;
            if (field.Text.Length > 65_536) return DefinitionDocumentParseResult.Reject("answer-budget-exceeded");
        }
        UpdateOrigins(state.RootInput, [], before: JsonSerializer.SerializeToElement(original.Values),
            after: JsonSerializer.SerializeToElement(replacement.Values));
        state.Root.Clear();
        foreach ((string name, JsonElement value) in replacement.Values) state.Root.Add(name, value);
        state.Omitted.Clear();
        state.Omitted.UnionWith(replacement.Omitted);
        cancellationToken.ThrowIfCancellationRequested();
        return new(new(session, generation, state, _changes, cancellationToken)
        {
            ChangedFields = _changedFields,
            RetiredRows = _retiredRows
        }, []);
    }

    private void RetireChangedRows(JsonElement? before, JsonElement? after, string identity, string[] remaining)
    {
        foreach (string segment in remaining) identity += "-key-" + Convert.ToHexString(Encoding.UTF8.GetBytes(segment));
        if (before is { } old && after is { } next && JsonElement.DeepEquals(element1: old, element2: next)) return;
        if (before is { ValueKind: JsonValueKind.Array } || after is { ValueKind: JsonValueKind.Array })
        {
            _retiredRows.Add(identity);
            return;
        }
        IEnumerable<string> names = (before is { ValueKind: JsonValueKind.Object } b ? b.EnumerateObject().Select(p => p.Name) : [])
            .Union(after is { ValueKind: JsonValueKind.Object } a ? a.EnumerateObject().Select(p => p.Name) : [], StringComparer.Ordinal);
        foreach (string name in names)
            RetireChangedRows(before: Member(before, name), after: Member(after, name), identity, [name]);
    }
}
