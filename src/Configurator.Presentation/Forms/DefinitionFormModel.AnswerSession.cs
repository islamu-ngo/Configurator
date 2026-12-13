namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;
using Configurator.Presentation.Commands;

public sealed partial class DefinitionFormModel
{
    private sealed class AnswerSession(FormLifetime lifetime)
    {
        internal bool ClearPrivateState()
        {
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                using (lifetime.UndoHistory.SuspendRecording())
                {
                    lifetime.NativeProfiles.RetireProfileSession();
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Profile));
                    lifetime.OutputCommands.RetireOutputWorkflow(clearHistory: true);
                    lifetime.TransferCommands.RetireTransferReviews();
                    lifetime.Imports.Retire();
                    lifetime.Documents.Retire();
                    Dictionary<string, JsonElement>? originalBranches = lifetime.Index!.Root.HasVariants ? lifetime.Editing.Root.ToDictionary() : null;
                    bool hasProtectedRoots = DefinitionSecretPolicy.IsProtected(lifetime.Form.Definition.Configuration);
                    bool configurationProtected = DefinitionSecretPolicy.DeclaresProtected(lifetime.Form.Definition.Configuration);
                    new DefinitionAnswerRetirement(lifetime.Form, lifetime.Editing, lifetime.Index).ClearProtected(configurationProtected);
                    if (originalBranches is not null)
                        foreach (string identity in lifetime.RootEdits.ChangedBranchIdentities(replacement: lifetime.Editing.Root, original: originalBranches))
                            lifetime.Editing.RetireBranch(identity);
                    lifetime.UndoHistory.PurgeProtected(lifetime.Form.Definition, lifetime.Form.Fields, IsProtectedPathForUndo);
                    lifetime.WorkspaceBaseline.ScrubProtected(configurationProtected, IsProtectedPathForUndo);
                    lifetime.HistoryCommands.NotifyUndoPropertiesChanged();
                    if (hasProtectedRoots) lifetime.PublishInput();
                    else lifetime.SecretOperations.NotifySessions(SecretSessionRetirement.ConsentChanged);
                    return hasProtectedRoots;
                }
            }
        }

        internal bool RequiresMaskingAt(IReadOnlyList<string> path, bool literal)
        {
            bool found = literal
                ? lifetime.Form.TryRootMetadata(path, out DefinitionFormIndex.Node node, out _, out bool inheritedProtected)
                : lifetime.Form.TryMetadataNode(path, out node, out _, out inheritedProtected);
            return !found || inheritedProtected || node.IsProtected;
        }

        internal void SetSecretEntryEnabled(bool enabled)
        {
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.NativeComplete) return;
                DefinitionSessionPrivacy next = enabled ? DefinitionSessionPrivacy.BrowserSecretsEnabled
                    : DefinitionSessionPrivacy.BrowserNoSecrets;
                if (lifetime.Form.SessionPrivacy == next) return;
                using (lifetime.UndoHistory.SuspendRecording())
                {
                    lifetime.Editing.Privacy = next;
                    lifetime.OutputCommands.RetireOutputWorkflow(clearHistory: true);
                    lifetime.TransferCommands.RetireTransferReviews();
                    if (!enabled)
                    {
                        lifetime.NativeProfiles.RetireProfileSession();
                        lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Profile));
                        new DefinitionAnswerRetirement(lifetime.Form, lifetime.Editing, lifetime.Index!).RevokeSecrets();
                        lifetime.UndoHistory.PurgeSecrets(lifetime.Form.Definition, lifetime.Form.Fields, IsSecretPathForUndo);
                        lifetime.WorkspaceBaseline.ScrubSecrets(IsSecretPathForUndo);
                        lifetime.HistoryCommands.NotifyUndoPropertiesChanged();
                    }
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SessionPrivacy));
                    lifetime.PublishInput();
                    lifetime.SecretOperations.NotifySessions(SecretSessionRetirement.ConsentChanged);
                }
            }
        }

        internal async Task<DefinitionImportResult> ImportAsync(string artifactId,
            Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(read);
            AnswerSnapshot original;
            HashSet<DefinitionFieldId> replaceableDefaults;
            long generation;
            using (lifetime.Form.BeginMutation())
            {
                lifetime.Imports.Retire();
                if (lifetime.Form.SessionPrivacy == DefinitionSessionPrivacy.BrowserNoSecrets)
                    return new(Succeeded: false, null, "import-secret-consent-required");
                original = lifetime.Form.Snapshot();
                generation = lifetime.Imports.Generation;
                replaceableDefaults = lifetime.Imports.ReplaceableDefaults();
            }
            return await DefinitionFormImport.ConsumeAsync(lifetime.Form.Definition, artifactId, original, replaceableDefaults, read,
                result => AdoptImportedResult(result, revision: original.InputRevision, generation: generation, cancellationToken),
                cancellationToken).ConfigureAwait(continueOnCapturedContext: true);
        }

        internal DefinitionImportResult AdoptImportedResult(DefinitionImportResult result, long revision,
            long generation, CancellationToken cancellationToken)
        {
            using (lifetime.Form.BeginMutation(PresentationStrings.Get(key: "UndoActionImport", locale: lifetime.Form.Locale)))
            {
                if (!lifetime.Imports.IsCurrent(generation: generation, revision: revision, cancellationToken))
                    return new(Succeeded: false, null, "import-stale");
                if (!lifetime.Imports.HasStorage(result.Answers!))
                    return new(Succeeded: false, null, "import-workspace-unsupported");
                if (DefinitionFormImport.FindConflict(result, lifetime.Editing, lifetime.Form.ProfileBlocks) is { } conflict) return conflict;
                IReadOnlyList<string> retiredBranches = lifetime.RootEdits.ChangedBranchIdentities(result.Answers!.Values);
                foreach (DefinitionFieldInput field in lifetime.Form.Fields.Where(field => result.ProvidedFields.Contains(field.Definition.Id)))
                    if (result.Answers!.Values.TryGetValue(field.Definition.Name, out JsonElement value))
                    {
                        lifetime.EditorStateQueries.ClearRowIdentities([field.Definition.Id.ToString()]);
                        field.SetImported(value);
                    }
                foreach ((string name, JsonElement value) in result.Answers!.Values)
                    if (!lifetime.Form.Fields.Any(field => field.Definition.Name == name))
                    {
                        lifetime.Editing.Root[name] = value.Clone();
                        lifetime.RootEdits.RecordRootOrigin([name], DefinitionAnswerOrigin.Imported);
                    }
                lifetime.Omitted.Clear();
                lifetime.Omitted.UnionWith(result.Answers!.Omitted);
                foreach (string identity in retiredBranches) lifetime.Editing.RetireBranch(identity);
                lifetime.Editing.ResetCorrectionTiming();
                lifetime.PublishInput();
                return result;
            }
        }

        internal bool IsSecretPathForUndo(IReadOnlyList<string> path)
        {
            DefinitionPath literal = lifetime.Form.TryOrdinaryRootPath(path, out string[] ordinary) ? lifetime.Form.DataPath(ordinary) : DefinitionPath.FromSegments(path);
            return lifetime.Form.TryRootMetadata(literal.Segments, out DefinitionFormIndex.Node node, out bool inheritedSecret) &&
                   DefinitionSecretPolicy.IsSecret(node.Schema, inheritedSecret);
        }

        private bool IsProtectedPathForUndo(IReadOnlyList<string> path) =>
            RequiresMaskingAt(path, literal: true) ||
            (lifetime.Form.TryOrdinaryRootPath(path, out string[] ordinary) && RequiresMaskingAt(ordinary, literal: false));
    }
}
