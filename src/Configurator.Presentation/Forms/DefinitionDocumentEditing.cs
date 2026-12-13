namespace Configurator.Presentation;

using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Dotenv;

public sealed partial class DefinitionFormModel
{
    internal object DocumentGate => _lifetime.Gate;

    /// <summary>Replaces the previous document lease. Coverage is available before browser consent.</summary>
    public DefinitionDocumentSession OpenDocument(DefinitionDocumentRepresentation representation =
        DefinitionDocumentRepresentation.Canonical, string? artifactId = null) => _lifetime.Documents.Open(representation, artifactId);
    internal bool DocumentIsCurrent(DefinitionDocumentSession session) => _lifetime.Documents.IsCurrent(session);
    internal DefinitionAcceptedEditingState CaptureDocumentState(DefinitionDocumentSession session) => _lifetime.Documents.Capture(session);
    internal byte[] ReadDocumentSource(DefinitionDocumentSession session, CancellationToken cancellationToken) =>
        _lifetime.Documents.ReadSource(session, cancellationToken);
    internal DefinitionDocumentApplyResult AdoptDocument(DefinitionDocumentSession session,
        DefinitionDocumentCandidate candidate, CancellationToken cancellationToken) => _lifetime.Documents.Adopt(session, candidate, cancellationToken);

    private sealed class DocumentLease(FormLifetime lifetime) : IDisposable
    {
        private DefinitionDocumentSession? _session;
        private long _privacyGeneration;

        internal DefinitionDocumentSession Open(DefinitionDocumentRepresentation representation, string? artifactId)
        {
            if (!Enum.IsDefined(representation)) throw new ArgumentOutOfRangeException(nameof(representation));
            if (representation == DefinitionDocumentRepresentation.Environment) ArgumentNullException.ThrowIfNull(artifactId);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (representation == DefinitionDocumentRepresentation.Environment
                    && !lifetime.Form.Definition.Artifacts.Any(artifact => artifact.Id == artifactId && artifact.Format == DefinitionArtifactFormat.Dotenv))
                    throw new ArgumentException(message: "document-artifact-invalid", paramName: nameof(artifactId));
                Retire();
                return _session = new(lifetime.Form, representation, artifactId, _privacyGeneration);
            }
        }

        public void Dispose() => Retire();

        internal void Retire()
        {
            _session?.Dispose();
            _session = null;
            _privacyGeneration = checked(_privacyGeneration + 1);
        }

        internal bool IsCurrent(DefinitionDocumentSession session) => !lifetime.Disposed
            && ReferenceEquals(objA: _session, objB: session)
            && session.InputRevision == lifetime.Form.InputRevision
            && session.PrivacyGeneration == _privacyGeneration && session.Privacy == lifetime.Form.SessionPrivacy;

        internal DefinitionAcceptedEditingState Capture(DefinitionDocumentSession session)
        {
            if (DocumentDraftConflict(session)) throw new InvalidOperationException("document-draft-conflict");
            return lifetime.Editing.Capture();
        }

        private bool DocumentDraftConflict(DefinitionDocumentSession session) =>
            lifetime.Form.Fields.Any(field => field.InputDiagnostics.Any(diagnostic =>
                session.Scope.Any(scope => scope.Overlaps(
                    DefinitionPath.FromSegments([field.Definition.Name, .. diagnostic.RelativePath])))));

        internal byte[] ReadSource(DefinitionDocumentSession session, CancellationToken cancellationToken)
        {
            if (DocumentDraftConflict(session)) throw new InvalidOperationException("document-draft-conflict");
            AnswerSnapshot supplied = lifetime.Form.Snapshot();
            if (DefinitionDocumentEditing.HasInvalidRepresentedValues(lifetime.Form.Definition, session.Scope,
                DefinitionValidator.Validate(lifetime.Form.Definition, supplied, cancellationToken)) &&
                !(lifetime.Form.Definition.Configuration.Variants.Count > 0 && supplied.Values.Count == 0))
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
            return AnswerSnapshotCodec.Serialize(new AnswerSnapshot(lifetime.Form.InputRevision,
                DefinitionDocumentEditing.Values(values), supplied.Omitted.Where(path =>
                    session.Scope.Any(scope => scope.IsPrefixOf(path)))));
        }

        /// <summary>The only document commit seam. Everything before Adopt operates on detached state.</summary>
        internal DefinitionDocumentApplyResult Adopt(DefinitionDocumentSession session,
            DefinitionDocumentCandidate candidate, CancellationToken cancellationToken)
        {
            bool committed = false;
            long revision = session.InputRevision;
            try
            {
                using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionDocument", locale: lifetime.Form.Locale)))
                {
                    if (CheckDocumentAdmission(session, candidate, cancellationToken) is { } rejection) return rejection;
                    DefinitionAcceptedEditingState? replacement = candidate.Replacement;
                    if (replacement is null) return new(Succeeded: false, "document-consumed", lifetime.Form.InputRevision);
                    // Row tokens may have been allocated by read-only rendering since capture.
                    // Carry those forward, excluding only containers actually changed by this candidate.
                    lifetime.Editing.CopyRowsTo(replacement, candidate.RetiredRows);
                    revision = checked(lifetime.Form.InputRevision + 1);
                    if (CancelDocumentIfRequested(candidate, cancellationToken) is { } cancelled) return cancelled;
                    candidate.Consume();
                    IReadOnlyList<string> retiredBranches = lifetime.RootEdits.ChangedBranchIdentities(replacement.Root);
                    DefinitionFieldState[] retired = candidate.ChangedFields.Select(lifetime.Editing.Input).ToArray();
                    lifetime.Editing.Adopt(replacement);
                    foreach (string identity in retiredBranches) lifetime.Editing.RetireBranch(identity);
                    committed = true;
                    foreach (DefinitionFieldState field in retired) field.Retire();
                    lifetime.PublishInput();
                    foreach (int index in candidate.ChangedFields) lifetime.Form.Fields[index].NotifyDocumentChanged();
                }
                return new(Succeeded: true, "document-applied", revision);
            }
            catch (Exception exception) when (committed && Configurator.Core.ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Preserve the accepted document revision and flag observer failure instead of restoring the prior payload.
                // Observers may throw or make newer reentrant edits after commit.
                // Their failure is not rejection and must never restore the prior payload.
                return new(Succeeded: true, "document-applied", revision, ObserverFailed: true);
            }
            catch (OperationCanceledException)
            {
                candidate.Dispose();
                return new(Succeeded: false, "document-cancelled", lifetime.Form.InputRevision);
            }
        }

        private DefinitionDocumentApplyResult? CheckDocumentAdmission(DefinitionDocumentSession session,
            DefinitionDocumentCandidate candidate, CancellationToken cancellationToken)
        {
            if (!candidate.BelongsTo(session) || !session.IsCurrent(candidate.Generation)
                || lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                return new(Succeeded: false, "document-stale", lifetime.Form.InputRevision);
            if (CancelDocumentIfRequested(candidate, cancellationToken) is { } cancelled) return cancelled;
            if (session.EnvironmentScope is { } scope && !scope.IsCurrent(lifetime.Form.Definition, lifetime.Form.Snapshot(), cancellationToken))
                return new(Succeeded: false, "document-stale", lifetime.Form.InputRevision);
            return null;
        }

        private DefinitionDocumentApplyResult? CancelDocumentIfRequested(DefinitionDocumentCandidate candidate,
            CancellationToken cancellationToken)
        {
            if (!cancellationToken.IsCancellationRequested && !candidate.CancellationToken.IsCancellationRequested)
                return null;
            candidate.Dispose();
            return new(Succeeded: false, "document-cancelled", lifetime.Form.InputRevision);
        }
    }
}

internal static class DefinitionDocumentEditing
{
    internal static DefinitionDocumentParseResult Parse(PreparationDefinition definition, DefinitionDocumentSession session,
        long generation, DefinitionAcceptedEditingState state, ReadOnlyMemory<byte> source,
        DefinitionDocumentApplyMode mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new DefinitionDocumentProposal(definition, session, Snapshot(state))
            .Parse(generation, state, source, mode, cancellationToken);
    }

    internal static bool HasInvalidRepresentedValues(PreparationDefinition definition,
        IReadOnlyList<DefinitionPath> scope, DefinitionValidationResult validation) =>
        validation.Diagnostics.Any(diagnostic => diagnostic.Code != "value-required"
            && (diagnostic.FieldId.Length == 0 || scope.Any(path =>
                path.Overlaps(DefinitionPath.FromSegments([
                    definition.Fields.FirstOrDefault(field => field.Id.ToString() == diagnostic.FieldId)?.Name ?? diagnostic.FieldId,
                    .. diagnostic.RelativePath])))));

    internal static bool PublicSuppliedValues(DefinitionNode schema, JsonElement value)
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

    internal static void UpdateOrigins(DefinitionFieldState field, string[] path, JsonElement? before, JsonElement? after)
    {
        if (Unchanged(before: before, after: after)) return;
        if (before is { ValueKind: JsonValueKind.Object } old && after is { ValueKind: JsonValueKind.Object } next)
        {
            foreach (string name in old.EnumerateObject().Select(p => p.Name).Union(next.EnumerateObject().Select(p => p.Name)))
            {
                string[] childPath = [.. path, name];
                JsonElement? previous = Member(old, name);
                JsonElement? replacement = Member(next, name);
                if (Unchanged(before: previous, after: replacement))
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

    private static bool Unchanged(JsonElement? before, JsonElement? after) =>
        before is { } old && after is { } next && JsonElement.DeepEquals(element1: old, element2: next);

    private static JsonElement? PreviousRow(JsonElement? previous, int index) =>
        previous is { ValueKind: JsonValueKind.Array } prior && index < prior.GetArrayLength() ? prior[index] : null;

    internal static JsonElement? Member(JsonElement? value, string name) =>
        value is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(name, out JsonElement child) ? child : null;

    internal static bool RetainsSuppliedChange(JsonElement supplied, JsonElement? effective, JsonElement? previous)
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
                previous: PreviousRow(previous, index))).All(valid => valid);
        return effective is { } value && JsonElement.DeepEquals(element1: supplied, element2: value);
    }

    internal static AnswerSnapshot Snapshot(DefinitionAcceptedEditingState state) =>
        new(state.InputRevision, state.Root, state.Omitted);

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
