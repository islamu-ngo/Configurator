namespace Configurator.Presentation;

using Configurator.Core.Definitions;

public sealed partial class DefinitionFormModel
{
    private sealed class WorkspaceReview(FormLifetime lifetime)
    {
        internal long GetSectionScalarEpoch(string sectionId)
        {
            ArgumentNullException.ThrowIfNull(sectionId);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Rendering.Epochs(lifetime.Index!).SectionEpoch(sectionId);
            }
        }

        internal long GetRootScalarEpoch(string fieldId)
        {
            ArgumentNullException.ThrowIfNull(fieldId);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Rendering.Epochs(lifetime.Index!).RootEpoch(fieldId);
            }
        }

        internal DefinitionFormProjection Projection
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return lifetime.Rendering.Projection();
                }
            }
        }

        internal IReadOnlyList<DefinitionDiagnostic> InputDiagnostics
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return Array.AsReadOnly(lifetime.Form.Facts.InputDiagnostics.Select(lifetime.Form.SafeInputDiagnostic).ToArray());
                }
            }
        }

        internal IReadOnlyList<DefinitionFieldInput> VisibleFields
        {
            get
            {
                DefinitionFormProjection projection = Projection;
                return Array.AsReadOnly(lifetime.Form.Fields.Where(input => projection.IsFieldVisible(input.Definition.Id.ToString())).ToArray());
            }
        }

        internal bool HasInputErrors
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return lifetime.Form.Facts.HasInputErrors;
                }
            }
        }

        internal bool HasInputError(IReadOnlyList<string> path)
        {
            ArgumentNullException.ThrowIfNull(path);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.RootEdits.IsRootLocation(path))
                    return lifetime.Editing.RootInput.InvalidPaths.Any(existing => existing.SequenceEqual(path));
                return path.Count > 0 && lifetime.Index!.TryGetFieldPosition(path[0], out int position) &&
                    lifetime.Form.Fields[position].HasInputError(path);
            }
        }

        internal bool HasWorkspaceChanges
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return WorkspaceChanges.HasChanges;
                }
            }
        }

        internal WorkspaceChangeFacts WorkspaceChanges => lifetime.WorkspaceBaseline.Changes;

        internal AnswerSnapshot Snapshot()
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Editing.Snapshot(lifetime.Mutations.InProgress);
            }
        }

        internal DefinitionValidationResult Validate()
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.Validation;
            }
        }

        internal DefinitionValidationResult CheckConfiguration()
        {
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Editing.ExplicitCheck)
                {
                    lifetime.Editing.ExplicitCheck = true;
                    lifetime.Form.BumpScalarStampEpoch();
                    lifetime.InvalidateView();
                }
                return lifetime.Form.Facts.Validation;
            }
        }

        internal DefinitionDiagnostic? GetNextActionableDiagnostic(string? preferredSectionId = null)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.GetNextActionableDiagnostic(lifetime.Form, preferredSectionId ?? lifetime.View.CurrentSectionId);
            }
        }

        internal WorkspaceActionableTarget? ResolveNextActionableTarget(string? preferredSectionId = null) =>
            ResolveNextTarget(preferredSectionId, CorrectionPriority.ErrorsThenRequired);

        internal WorkspaceActionableTarget? ResolveNextErrorTarget(string? preferredSectionId = null) =>
            ResolveNextTarget(preferredSectionId, CorrectionPriority.ErrorsOnly);

        internal WorkspaceActionableTarget? ResolveNextRequiredTarget(string? preferredSectionId = null) =>
            ResolveNextTarget(preferredSectionId, CorrectionPriority.RequiredFirst);

        private WorkspaceActionableTarget? ResolveNextTarget(string? preferredSectionId, CorrectionPriority priority)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.ResolveNextActionableTarget(lifetime.Form, preferredSectionId ?? lifetime.View.CurrentSectionId, priority);
            }
        }

        internal IReadOnlyList<DefinitionPath> GetDeclaredControllerDependents(DefinitionPath controller)
        {
            ArgumentNullException.ThrowIfNull(controller);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Index is { } index && index.DependentsByController.TryGetValue(controller, out var impact)
                    ? impact.Fields : [];
            }
        }

        internal WorkspaceActionableTarget? ResolveActionableTarget(DefinitionDiagnostic diagnostic)
        {
            ArgumentNullException.ThrowIfNull(diagnostic);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return lifetime.Form.Facts.ResolveActionableTarget(lifetime.Form, diagnostic);
            }
        }

        internal DiscoveryZeroMatchSummary? GetDiscoveryZeroMatchSummary()
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return Projection.Discovery.ZeroMatchSummary;
            }
        }

        internal DefinitionDiscoveryEntry? GetFieldMetadata(DefinitionPath dataPath)
        {
            ArgumentNullException.ThrowIfNull(dataPath);
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                DefinitionFormProjection projection = Projection;
                DefinitionFormFacts facts = lifetime.Form.Facts;
                IReadOnlyDictionary<string, DefinitionPath> literalPaths = facts.EntryLiteralPaths.Value;
                foreach (DefinitionDiscoveryEntry entry in projection.Entries)
                {
                    if (literalPaths.TryGetValue(DefinitionFormFacts.SafePathKey(entry.FieldId, entry.RelativePath), out DefinitionPath? path) &&
                        path == dataPath)
                    {
                        return entry;
                    }
                }
                return null;
            }
        }

        internal IReadOnlyList<WorkspaceCommandDescriptor> GetAvailableCommands(string? query = null)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                return new WorkspaceCommandCatalog
                {
                    Navigation = Projection.Navigation,
                    Locale = lifetime.Form.Locale,
                    Privacy = lifetime.Form.SessionPrivacy,
                    CanUndo = lifetime.Form.CanUndo,
                    CanRedo = lifetime.Form.CanRedo
                }.Find(query);
            }
        }
    }
}
