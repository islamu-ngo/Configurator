namespace Configurator.Presentation;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;
using Configurator.Core.Environment;

public sealed partial class DefinitionFormModel
{
    private DefinitionDocumentSession? _documentSession;
    private long _documentPrivacyGeneration;
    internal object DocumentGate => _gate;

    /// <summary>Replaces the previous document lease. Coverage is available before browser consent.</summary>
    public DefinitionDocumentSession OpenDocument(DefinitionDocumentRepresentation representation =
        DefinitionDocumentRepresentation.Canonical, string? artifactId = null)
    {
        if (!Enum.IsDefined(representation)) throw new ArgumentOutOfRangeException(nameof(representation));
        if (representation == DefinitionDocumentRepresentation.Environment) ArgumentNullException.ThrowIfNull(artifactId);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (representation == DefinitionDocumentRepresentation.Environment
                && !Definition.Artifacts.Any(artifact => artifact.Id == artifactId && artifact.Format == DefinitionArtifactFormat.Dotenv))
                throw new ArgumentException(message: "document-artifact-invalid", paramName: nameof(artifactId));
            RetireDocument();
            return _documentSession = new(this, representation, artifactId, _documentPrivacyGeneration);
        }
    }

    private void RetireDocument()
    {
        _documentSession?.Dispose();
        _documentSession = null;
        _documentPrivacyGeneration = checked(_documentPrivacyGeneration + 1);
    }

    internal bool DocumentIsCurrent(DefinitionDocumentSession session) => !_disposed
        && ReferenceEquals(objA: _documentSession, objB: session)
        && session.InputRevision == InputRevision
        && session.PrivacyGeneration == _documentPrivacyGeneration && session.Privacy == SessionPrivacy;

    internal DefinitionAcceptedEditingState CaptureDocumentState(DefinitionDocumentSession session)
    {
        if (DocumentDraftConflict(session)) throw new InvalidOperationException("document-draft-conflict");
        return _editing.Capture();
    }

    private bool DocumentDraftConflict(DefinitionDocumentSession session) =>
        Fields.Any(field => field.InputDiagnostics.Any(diagnostic =>
            session.Scope.Any(scope => DefinitionDocumentEditing.Overlaps(left: scope,
                right: DefinitionPath.FromSegments([field.Definition.Name, .. diagnostic.RelativePath])))));

    internal byte[] ReadDocumentSource(DefinitionDocumentSession session, CancellationToken cancellationToken)
    {
        if (DocumentDraftConflict(session)) throw new InvalidOperationException("document-draft-conflict");
        AnswerSnapshot supplied = Snapshot();
        if (DefinitionDocumentEditing.HasInvalidRepresentedValues(Definition, session.Scope,
            DefinitionValidator.Validate(Definition, supplied, cancellationToken)) &&
            !(Definition.Configuration.Variants.Count > 0 && supplied.Values.Count == 0))
            throw new InvalidOperationException("document-value-invalid");
        if (session.EnvironmentScope is { } environment)
        {
            var entries = environment.FormatValues(supplied, cancellationToken).Select(entry =>
                new DotenvEntry(key: entry.Key, value: entry.Value, DotenvEntryKind.LocalHumanValue, isSecret: false, DotenvProvenance.UserInput));
            cancellationToken.ThrowIfCancellationRequested();
            DotenvRenderResult rendered = environment.EnvironmentDialect is { } dialect
                ? DotenvCodec.Render(new(entries), finalNewline: true, dialect, DotenvPurpose.EditableValues)
                : DotenvCodec.Render(new(entries), finalNewline: true, DotenvPurpose.EditableValues);
            if (!rendered.Succeeded) throw new InvalidOperationException("document-source-invalid");
            return rendered.Bytes.ToArray();
        }
        var values = new JsonObject();
        foreach (DefinitionPath path in session.Scope)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DefinitionDocumentEditing.TryRead(supplied.Values, path, out JsonElement value))
                DefinitionDocumentEditing.Set(values, path, value);
        }
        return AnswerSnapshotCodec.Serialize(new AnswerSnapshot(InputRevision,
            DefinitionDocumentEditing.Values(values), supplied.Omitted.Where(path =>
                session.Scope.Any(scope => DefinitionDocumentEditing.Prefix(prefix: scope, path: path)))));
    }

    /// <summary>The only document commit seam. Everything before Adopt operates on detached state.</summary>
    internal DefinitionDocumentApplyResult AdoptDocument(DefinitionDocumentSession session,
        DefinitionDocumentCandidate candidate, CancellationToken cancellationToken)
    {
        bool committed = false;
        long revision = session.InputRevision;
        try
        {
            using (BeginMutation(PresentationStrings.Get(key: "UndoActionDocument", locale: Locale)))
            {
                if (!candidate.BelongsTo(session) || !session.IsCurrent(candidate.Generation)
                    || SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                    return new(Succeeded: false, "document-stale", InputRevision);
                if (cancellationToken.IsCancellationRequested || candidate.CancellationToken.IsCancellationRequested)
                {
                    candidate.Dispose();
                    return new(Succeeded: false, "document-cancelled", InputRevision);
                }
                if (session.EnvironmentScope is { } scope && !scope.IsCurrent(Definition, Snapshot(), cancellationToken))
                    return new(Succeeded: false, "document-stale", InputRevision);
                DefinitionAcceptedEditingState? replacement = candidate.Replacement;
                if (replacement is null) return new(Succeeded: false, "document-consumed", InputRevision);
                // Row tokens may have been allocated by read-only rendering since capture.
                // Carry those forward, excluding only containers actually changed by this candidate.
                _editing.CopyRowsTo(replacement, candidate.RetiredRows);
                revision = checked(InputRevision + 1);
                if (cancellationToken.IsCancellationRequested || candidate.CancellationToken.IsCancellationRequested)
                {
                    candidate.Dispose();
                    return new(Succeeded: false, "document-cancelled", InputRevision);
                }
                candidate.Consume();
                IReadOnlyList<string> retiredBranches = ChangedBranchIdentities(replacement.Root);
                DefinitionFieldState[] retired = candidate.ChangedFields.Select(_editing.Input).ToArray();
                _editing.Adopt(replacement);
                foreach (string identity in retiredBranches) _editing.RetireBranch(identity);
                committed = true;
                foreach (DefinitionFieldState field in retired) field.Retire();
                OnInputChanged();
                foreach (int index in candidate.ChangedFields) Fields[index].NotifyDocumentChanged();
            }
            return new(Succeeded: true, "document-applied", revision);
        }
        catch (Exception) when (committed)
        {
            // Containment reason: Preserve the accepted document revision and flag observer failure instead of restoring the prior payload.
            // Observers may throw or make newer reentrant edits after commit.
            // Their failure is not rejection and must never restore the prior payload.
            return new(Succeeded: true, "document-applied", revision, ObserverFailed: true);
        }
        catch (OperationCanceledException)
        {
            candidate.Dispose();
            return new(Succeeded: false, "document-cancelled", InputRevision);
        }
    }
}

internal static class DefinitionDocumentEditing
{
    internal static IReadOnlyList<DefinitionDocumentCoverage> CaptureCoverage(DefinitionNode root,
        DefinitionConfigurationContext? context = null, AnswerSnapshot? answers = null)
    {
        var result = new List<DefinitionDocumentCoverage>();
        HashSet<DefinitionPath>? selected = context?.RelevantLocations.ToHashSet();
        if (root.AdditionalProperties is not null || root.Variants.Count > 0)
        {
            DefinitionNode represented = root;
            if (root.Variants.Count > 0)
            {
                DefinitionNode? branch = answers is null ? null :
                    DefinitionValidator.SelectVariant(root, JsonSerializer.SerializeToElement(answers.Values));
                if (branch is null)
                {
                    result.Add(new(DefinitionPath.FromSegments([]),
                        DefinitionSensitivityPolicy.SensitivityOf(root) == FieldSensitivity.Public));
                    return Array.AsReadOnly(result.ToArray());
                }
                represented = branch;
            }
            Visit(represented, DefinitionPath.FromSegments([]), DefinitionSensitivityPolicy.SensitivityOf(root));
            return Array.AsReadOnly(result.ToArray());
        }
        foreach ((string name, DefinitionNode node) in root.Properties)
            Visit(node, DefinitionPath.FromSegments([name]), DefinitionSensitivityPolicy.SensitivityOf(root));
        return Array.AsReadOnly(result.ToArray());

        void Visit(DefinitionNode node, DefinitionPath path, FieldSensitivity inherited)
        {
            bool ownPublic = inherited == FieldSensitivity.Public
                && DefinitionSensitivityPolicy.SensitivityOf(node) == FieldSensitivity.Public;
            if (selected is not null && !selected.Contains(path)) result.Add(new(path, Editable: false));
            else if (ownPublic && EntirelyPublic(node) && (selected is null ||
                node.Type is not (DefinitionNodeType.Mapping or DefinitionNodeType.Sequence))) result.Add(new(path, Editable: true));
            else if (ownPublic && node.Type == DefinitionNodeType.Mapping && node.Variants.Count == 0)
            {
                foreach ((string name, DefinitionNode child) in node.Properties)
                    Visit(child, DefinitionPath.FromSegments([.. path.Segments, name]), FieldSensitivity.Public);
                if (node.AdditionalProperties is not null) result.Add(new(path, Editable: false));
            }
            else if (ownPublic && EntirelyPublic(node) && answers is not null &&
                TryRead(answers.Values, path, out JsonElement supplied) && SelectedTree(supplied, path) &&
                answers.Omitted.Where(omitted => Prefix(prefix: path, path: omitted)).All(omitted => selected!.Contains(omitted)))
                result.Add(new(path, Editable: true));
            else result.Add(new(path, Editable: false));
        }
        bool SelectedTree(JsonElement value, DefinitionPath path)
        {
            if (!selected!.Contains(path)) return false;
            if (value.ValueKind == JsonValueKind.Object)
                return value.EnumerateObject().All(member => SelectedTree(member.Value,
                    DefinitionPath.FromSegments([.. path.Segments, member.Name])));
            if (value.ValueKind == JsonValueKind.Array)
                return value.EnumerateArray().Select((item, index) => SelectedTree(item,
                    DefinitionPath.FromSegments([.. path.Segments, index.ToString(System.Globalization.CultureInfo.InvariantCulture)]))).All(active => active);
            return true;
        }
        static bool EntirelyPublic(DefinitionNode node) =>
            DefinitionSensitivityPolicy.SubtreeSensitivity(node) == FieldSensitivity.Public;
    }

    internal static DefinitionDocumentParseResult Parse(PreparationDefinition definition, DefinitionDocumentSession session,
        long generation, DefinitionAcceptedEditingState state, ReadOnlyMemory<byte> source,
        DefinitionDocumentApplyMode mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AnswerSnapshot original = Snapshot(state);
        var values = new JsonObject(original.Values.Select(pair =>
            KeyValuePair.Create(pair.Key, JsonNode.Parse(pair.Value.GetRawText()))));
        var omitted = original.Omitted.ToHashSet();
        var supplied = new Dictionary<DefinitionPath, JsonElement?>();
        var suppressions = new HashSet<DefinitionPath>();
        if (session.Representation == DefinitionDocumentRepresentation.Canonical)
        {
            AnswerSnapshot parsed = AnswerSnapshotCodec.ParseJson(source);
            if (session.Scope.Any(path => path.Segments.Count == 0) &&
                !PublicSuppliedValues(definition.Configuration, JsonSerializer.SerializeToElement(parsed.Values)))
                return DefinitionDocumentParseResult.Reject("document-out-of-scope");
            foreach ((string name, JsonElement value) in parsed.Values)
                if (!InScope(DefinitionPath.FromSegments([name]), value))
                    return DefinitionDocumentParseResult.Reject("document-out-of-scope");
            foreach (DefinitionPath path in parsed.Omitted)
                if (!session.Scope.Any(scope => Prefix(prefix: scope, path: path)))
                    return DefinitionDocumentParseResult.Reject("document-out-of-scope");
            foreach (DefinitionPath path in session.Scope)
                supplied.Add(path, TryRead(parsed.Values, path, out JsonElement value) ? value : null);
            suppressions.UnionWith(parsed.Omitted);

            bool InScope(DefinitionPath path, JsonElement value) =>
                session.Scope.Any(scope => Prefix(prefix: scope, path: path))
                || session.Scope.Any(scope => Prefix(prefix: path, path: scope)) && value.ValueKind == JsonValueKind.Object
                    && value.EnumerateObject().All(member => InScope(
                        DefinitionPath.FromSegments([.. path.Segments, member.Name]), member.Value));
        }
        else
        {
            DotenvParseResult parsed = session.EnvironmentScope!.EnvironmentDialect is { } dialect
                ? DotenvCodec.Parse(source, dialect, DotenvPurpose.EditableValues, cancellationToken)
                : DotenvCodec.Parse(source, DotenvPurpose.EditableValues, cancellationToken);
            if (!parsed.Succeeded)
                return new(null, parsed.Diagnostics.Select((item, index) => new DefinitionDocumentDiagnostic(
                    item.Code, Line: parsed.DiagnosticLocations[index].Line, Column: parsed.DiagnosticLocations[index].Column)),
                    parsed.DiagnosticsTruncated);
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
                    supplied.Add(mapping!.Path, value);
                }
            }
            if (diagnostics.Count != 0) return new(null, diagnostics);
            if (mode == DefinitionDocumentApplyMode.ReplaceRepresentedScope)
                foreach (DefinitionPath path in session.Scope.Where(path => !supplied.ContainsKey(path)))
                {
                    supplied.Add(path, null);
                    suppressions.Add(path);
                }
        }

        var changes = new List<DefinitionDocumentChange>();
        var changedFields = new HashSet<int>();
        var retiredRows = new HashSet<string>(StringComparer.Ordinal);
        foreach ((DefinitionPath path, JsonElement? value) in supplied)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool hadValue = TryRead(original.Values, path, out JsonElement before);
            DefinitionPath[] beforeOmissions = omitted.Where(item => Prefix(prefix: path, path: item)).ToArray();
            DefinitionPath[] afterOmissions = suppressions.Where(item => Prefix(prefix: path, path: item)).ToArray();
            bool valueChanged = hadValue != value.HasValue || hadValue && value is { } after && !JsonElement.DeepEquals(element1: before, element2: after);
            if (!valueChanged && beforeOmissions.ToHashSet().SetEquals(afterOmissions)) continue;
            // An unrepresented ancestor suppression cannot be silently removed by a child edit.
            if (omitted.Any(item => item != path && Prefix(prefix: item, path: path)))
                return DefinitionDocumentParseResult.Reject("document-omission-conflict");
            Set(values, path, value);
            omitted.ExceptWith(beforeOmissions);
            omitted.UnionWith(afterOmissions);
            DefinitionDocumentChangeKind kind = value.HasValue ? DefinitionDocumentChangeKind.Set
                : afterOmissions.Contains(path) ? DefinitionDocumentChangeKind.Omit : DefinitionDocumentChangeKind.Reset;
            changes.Add(new(path, kind));
            if (path.Segments.Count == 0)
            {
                foreach (int index in Enumerable.Range(start: 0, count: definition.Fields.Count)) changedFields.Add(index);
                retiredRows.Add("root-" + session.ViewIdentity);
                foreach (FieldDefinition field in definition.Fields)
                    RetireChangedRows(before: Member(hadValue ? before : null, field.Name), after: Member(value, field.Name),
                        "field-" + session.ViewIdentity + "-" +
                            Convert.ToHexString(Encoding.UTF8.GetBytes(field.Id)), []);
            }
            else
            {
                int fieldIndex = definition.Fields.ToList().FindIndex(field => field.Name == path.Segments[0]);
                if (fieldIndex >= 0)
                {
                    changedFields.Add(fieldIndex);
                    RetireChangedRows(before: hadValue ? before : null, after: value,
                        "field-" + session.ViewIdentity + "-" +
                            Convert.ToHexString(Encoding.UTF8.GetBytes(definition.Fields[fieldIndex].Id)),
                        path.Segments.Skip(1).ToArray());
                }
            }
        }
        AnswerSnapshot replacement = new(original.InputRevision, Values(values), omitted);
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition, replacement, cancellationToken);
        // Core owns shape, constraints and requiredness. Missing required values remain Review work.
        // Ignore unrelated existing errors, but never accept invalid supplied content in this document.
        if (HasInvalidRepresentedValues(definition, session.Scope, validation))
            return DefinitionDocumentParseResult.Reject("document-value-invalid");
        foreach ((DefinitionPath path, JsonElement? value) in supplied)
            if (value is { } actual && !RetainsSuppliedChange(actual,
                effective: validation.TryGetEffectiveValue(path, out JsonElement effective) ? effective : null,
                previous: TryRead(original.Values, path, out JsonElement previous) ? previous : null))
                return DefinitionDocumentParseResult.Reject("document-value-inactive");
        for (int index = 0; index < definition.Fields.Count; index++)
        {
            if (!changedFields.Contains(index)) continue;
            DefinitionFieldState field = state.Inputs[index];
            JsonElement? next = replacement.Values.TryGetValue(definition.Fields[index].Name, out JsonElement value) ? value : null;
            UpdateOrigins(field, [definition.Fields[index].Id], before: field.Value, after: next);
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
        return new(new(session, generation, state, changes, cancellationToken)
        {
            ChangedFields = changedFields,
            RetiredRows = retiredRows
        }, []);

        void RetireChangedRows(JsonElement? before, JsonElement? after, string identity, string[] remaining)
        {
            foreach (string segment in remaining) identity += "-key-" + Convert.ToHexString(Encoding.UTF8.GetBytes(segment));
            if (before is { } old && after is { } next && JsonElement.DeepEquals(element1: old, element2: next)) return;
            if (before is { ValueKind: JsonValueKind.Array } || after is { ValueKind: JsonValueKind.Array })
            {
                retiredRows.Add(identity);
                return;
            }
            IEnumerable<string> names = (before is { ValueKind: JsonValueKind.Object } b ? b.EnumerateObject().Select(p => p.Name) : [])
                .Union(after is { ValueKind: JsonValueKind.Object } a ? a.EnumerateObject().Select(p => p.Name) : [], StringComparer.Ordinal);
            foreach (string name in names)
                RetireChangedRows(before: Member(before, name), after: Member(after, name), identity, [name]);
        }
    }

    internal static bool HasInvalidRepresentedValues(PreparationDefinition definition,
        IReadOnlyList<DefinitionPath> scope, DefinitionValidationResult validation) =>
        validation.Diagnostics.Any(diagnostic => diagnostic.Code != "value-required"
            && (diagnostic.FieldId.Length == 0 || scope.Any(path =>
                Overlaps(left: path, right: DefinitionPath.FromSegments([
                    definition.Fields.FirstOrDefault(field => field.Id == diagnostic.FieldId)?.Name ?? diagnostic.FieldId,
                    .. diagnostic.RelativePath])))));

    private static bool PublicSuppliedValues(DefinitionNode schema, JsonElement value)
    {
        if (DefinitionSensitivityPolicy.SensitivityOf(schema) != FieldSensitivity.Public) return false;
        if (schema.Variants.Count > 0)
            return DefinitionValidator.SelectVariant(schema, value) is { } branch && PublicSuppliedValues(branch, value);
        if (value.ValueKind == JsonValueKind.Object)
            return value.EnumerateObject().All(property =>
                (schema.Properties.GetValueOrDefault(property.Name) ?? schema.AdditionalProperties) is { } child &&
                PublicSuppliedValues(child, property.Value));
        return value.ValueKind != JsonValueKind.Array || schema.Items is not { } item ||
            value.EnumerateArray().All(child => PublicSuppliedValues(item, child));
    }

    private static void UpdateOrigins(DefinitionFieldState field, string[] path, JsonElement? before, JsonElement? after)
    {
        if (before is { } b && after is { } a && JsonElement.DeepEquals(element1: b, element2: a)) return;
        if (before is { ValueKind: JsonValueKind.Object } old && after is { ValueKind: JsonValueKind.Object } next)
        {
            foreach (string name in old.EnumerateObject().Select(p => p.Name).Union(next.EnumerateObject().Select(p => p.Name)))
            {
                string[] childPath = [.. path, name];
                JsonElement? previous = Member(old, name);
                JsonElement? replacement = Member(next, name);
                if (previous is { } retained && replacement is { } current && JsonElement.DeepEquals(element1: retained, element2: current))
                {
                    // Preserve the prior inherited origin before making this changed ancestor explicit.
                    DefinitionAnswerOrigin prior = field.Origins.Where(item => childPath.Take(item.Path.Length).SequenceEqual(item.Path))
                        .OrderByDescending(item => item.Path.Length).Select(item => item.Origin).FirstOrDefault(field.Origin);
                    field.Origins.RemoveAll(item => item.Path.SequenceEqual(childPath));
                    field.Origins.Add((childPath, prior));
                }
                else UpdateOrigins(field, childPath, before: previous, after: replacement);
            }
            field.Origins.RemoveAll(item => item.Path.SequenceEqual(path));
            if (path.Length == 1) field.Origin = DefinitionAnswerOrigin.Explicit;
            else field.Origins.Add((path, DefinitionAnswerOrigin.Explicit));
            return;
        }
        field.Origins.RemoveAll(item => item.Path.Take(path.Length).SequenceEqual(path));
        DefinitionAnswerOrigin origin = after.HasValue ? DefinitionAnswerOrigin.Explicit : DefinitionAnswerOrigin.Omitted;
        if (path.Length == 1) field.Origin = origin;
        else field.Origins.Add((path, origin));
    }

    private static JsonElement? Member(JsonElement? value, string name) =>
        value is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out JsonElement child) ? child : null;

    private static bool RetainsSuppliedChange(JsonElement supplied, JsonElement? effective, JsonElement? previous)
    {
        // Core intentionally hides inactive values. Preserve unchanged dormant answers,
        // but require every newly supplied value to survive Core's active validation.
        if (previous is { } old && JsonElement.DeepEquals(element1: supplied, element2: old)) return true;
        if (supplied.ValueKind == JsonValueKind.Object && effective is { ValueKind: JsonValueKind.Object })
            return supplied.EnumerateObject().All(member => RetainsSuppliedChange(
                member.Value, effective: Member(effective, member.Name), previous: Member(previous, member.Name)));
        if (supplied.ValueKind == JsonValueKind.Array && effective is { ValueKind: JsonValueKind.Array } rows
            && supplied.GetArrayLength() == rows.GetArrayLength())
            return supplied.EnumerateArray().Select((item, index) => RetainsSuppliedChange(item, effective: rows[index],
                previous: previous is { ValueKind: JsonValueKind.Array } prior && index < prior.GetArrayLength() ? prior[index] : null)).All(valid => valid);
        return effective is { } value && JsonElement.DeepEquals(element1: supplied, element2: value);
    }

    internal static AnswerSnapshot Snapshot(DefinitionAcceptedEditingState state) =>
        new(state.InputRevision, state.Root, state.Omitted);

    internal static bool Prefix(DefinitionPath prefix, DefinitionPath path) =>
        path.Segments.Take(prefix.Segments.Count).SequenceEqual(prefix.Segments, StringComparer.Ordinal);
    internal static bool Overlaps(DefinitionPath left, DefinitionPath right) => Prefix(prefix: left, path: right) || Prefix(prefix: right, path: left);
    internal static string Display(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    internal static Dictionary<string, JsonElement> Values(JsonObject root) =>
        root.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value), StringComparer.Ordinal);
    internal static bool TryRead(IReadOnlyDictionary<string, JsonElement> values, DefinitionPath path, out JsonElement value)
    {
        value = default;
        if (path.Segments.Count == 0)
        {
            value = JsonSerializer.SerializeToElement(values);
            return true;
        }
        if (!values.TryGetValue(path.Segments[0], out value)) return false;
        foreach (string segment in path.Segments.Skip(1))
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(segment, out value)) return false;
        return true;
    }
    internal static void Set(JsonObject root, DefinitionPath path, JsonElement? value)
    {
        if (path.Segments.Count == 0)
        {
            root.Clear();
            if (value is { ValueKind: JsonValueKind.Object } mapping)
                foreach (JsonProperty property in mapping.EnumerateObject())
                    root.Add(property.Name, JsonNode.Parse(property.Value.GetRawText()));
            return;
        }
        JsonObject parent = root;
        foreach (string segment in path.Segments.SkipLast(1))
        {
            if (parent[segment] is not JsonObject child)
            {
                if (!value.HasValue) return;
                if (parent.ContainsKey(segment)) throw new InvalidOperationException("document-container-conflict");
                parent[segment] = child = new JsonObject();
            }
            parent = child;
        }
        if (value.HasValue) parent[path.Segments[^1]] = JsonNode.Parse(value.Value.GetRawText());
        else parent.Remove(path.Segments[^1]);
    }
}
