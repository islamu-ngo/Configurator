namespace Configurator.Presentation;

using Configurator.Core.Definitions;
using Configurator.Presentation.Queries;

public sealed partial class DefinitionFormModel
{
    private sealed class ViewCommands(FormLifetime lifetime)
    {
        internal IReadOnlyList<DefinitionFormSection> DisplaySections
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return lifetime.Display.LocalizedSections(lifetime.Form.Locale);
                }
            }
        }

        internal IReadOnlyList<DefinitionFormExperience> DisplayExperiences
        {
            get
            {
                lock (lifetime.Gate)
                {
                    ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                    return lifetime.Display.LocalizedExperiences(lifetime.Form.Locale);
                }
            }
        }

        internal bool SelectLocale(string locale)
        {
            ArgumentNullException.ThrowIfNull(locale);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.Localization.Locales.Contains(locale, StringComparer.Ordinal)) return false;
            if (lifetime.Form.Locale == locale) return true;
            lifetime.View.Locale = locale;
            lifetime.Display.InvalidateLocalizedLayout();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Locale));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.Direction));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DisplaySections));
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DisplayExperiences));
            lifetime.InvalidateView();
            return true;
        }

        internal string? LocalizedText(DefinitionPath location, string? baseText)
        {
            lock (lifetime.Gate)
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                ArgumentNullException.ThrowIfNull(location);
                return lifetime.Localization.Text(locale: lifetime.Form.Locale, schemaPath: location.ToPointer(), baseText: baseText);
            }
        }

        internal void SetDisclosureOverride(FieldDisclosure? disclosure)
        {
            if (disclosure is { } value && !Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(disclosure));
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.View.ChangeDisclosure(disclosure)) return;
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DisclosureOverride));
            lifetime.InvalidateView();
        }

        internal bool SelectExperience(string id)
        {
            ArgumentNullException.ThrowIfNull(id);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            ViewSelection selection = lifetime.View.SelectExperience(id, lifetime.Form.Experiences);
            if (selection != ViewSelection.Changed) return selection == ViewSelection.Unchanged;
            lifetime.Display.InvalidateEntries();
            lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.SelectedExperienceId));
            lifetime.InvalidateView();
            return true;
        }

        internal void SetAllSectionsExpanded(bool expanded)
        {
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            lifetime.View.SetAllSectionsExpanded(expanded);
            lifetime.InvalidateView();
        }

        internal bool SetSectionExpanded(string sectionId, bool expanded)
        {
            ArgumentNullException.ThrowIfNull(sectionId);
            using var mutation = lifetime.Form.BeginMutation();
            ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
            if (!lifetime.View.SetSectionExpanded(lifetime.Form, sectionId, expanded)) return false;
            lifetime.InvalidateView();
            return true;
        }

        internal void SetDiscovery(string query)
        {
            SetDiscoverySelection(new(query, lifetime.Form.DiscoverySelection.IncludeInactive, lifetime.Form.DiscoverySelection.Facets, lifetime.Form.DiscoverySelection.Filter));
        }

        internal void SetDiscoverySelection(DefinitionDiscoverySelection selection)
        {
            ArgumentNullException.ThrowIfNull(selection);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                lifetime.View.DiscoverySelection = selection;
                lifetime.Display.InvalidateSearch();
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DiscoverySelection));
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.DiscoveryQuery));
                lifetime.PublishView(lifetime.Rendering.Current?.WithDiscovery(lifetime.Form.CurrentDiscovery));
            }
        }

        internal void SetWorkspaceDensity(WorkspaceDensity density)
        {
            if (!Enum.IsDefined(density)) throw new ArgumentOutOfRangeException(nameof(density));
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.View.PresentationOptions.Density == density) return;
                lifetime.View.PresentationOptions = lifetime.View.PresentationOptions with { Density = density };
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.PresentationOptions));
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.WorkspaceDensity));
                lifetime.InvalidateView();
            }
        }

        internal void SetWorkspaceNamingMode(WorkspaceNamingMode mode)
        {
            if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.View.PresentationOptions.NamingMode == mode) return;
                lifetime.View.PresentationOptions = lifetime.View.PresentationOptions with { NamingMode = mode };
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.PresentationOptions));
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.WorkspaceNamingMode));
                lifetime.InvalidateView();
            }
        }

        internal void SetWorkspaceStage(WorkspaceStage stage)
        {
            if (!Enum.IsDefined(stage)) throw new ArgumentOutOfRangeException(nameof(stage));
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (lifetime.View.PresentationOptions.Stage == stage) return;
                lifetime.View.PresentationOptions = lifetime.View.PresentationOptions with { Stage = stage };
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.PresentationOptions));
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.WorkspaceStage));
                lifetime.InvalidateView();
            }
        }

        internal void SetConfigureLayoutMode(ConfigureLayoutMode mode, DefinitionEditorVisibilityPolicy? editorVisibility = null)
        {
            if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (editorVisibility is { } explicitVisibility && !Enum.IsDefined(explicitVisibility))
                throw new ArgumentOutOfRangeException(nameof(editorVisibility));
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                (bool layoutChanged, bool visibilityChanged) = lifetime.View.SetLayout(mode, editorVisibility);
                if (!layoutChanged && !visibilityChanged) return;
                if (layoutChanged)
                {
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.PresentationOptions));
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.ConfigureLayoutMode));
                }
                if (visibilityChanged)
                {
                    lifetime.Display.InvalidateEntries();
                    lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.EditorVisibility));
                }
                lifetime.InvalidateView();
            }
        }

        internal bool RecordSectionOpened(string sectionId, bool acknowledgeNewlyRelevant = false)
        {
            ArgumentNullException.ThrowIfNull(sectionId);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Index!.SectionsById.ContainsKey(sectionId)) return false;
                if (!lifetime.View.RecordSectionOpened(sectionId, acknowledgeNewlyRelevant)) return true;
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.CurrentSectionId));
                lifetime.PublishView(DefinitionProjectionQueries.Navigate(lifetime.Form, lifetime.Rendering.Current, sectionId));
                return true;
            }
        }

        internal bool SetSectionReviewed(string sectionId, bool reviewed = true)
        {
            ArgumentNullException.ThrowIfNull(sectionId);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Index!.SectionsById.ContainsKey(sectionId)) return false;
                lifetime.View.SetSectionReviewed(sectionId, reviewed ? lifetime.Form.Facts : null);
                lifetime.Form.OnPropertyChanged(nameof(lifetime.Form.CurrentSectionId));
                lifetime.PublishView(DefinitionProjectionQueries.Navigate(lifetime.Form, lifetime.Rendering.Current, sectionId));
                return true;
            }
        }

        internal bool SetGroupExpanded(string sectionId, string groupId, bool expanded)
        {
            ArgumentNullException.ThrowIfNull(sectionId);
            ArgumentNullException.ThrowIfNull(groupId);
            using (lifetime.Form.BeginMutation())
            {
                ObjectDisposedException.ThrowIf(lifetime.Disposed, lifetime.Form);
                if (!lifetime.Index!.SectionsById.TryGetValue(sectionId, out DefinitionFormSection? section) ||
                    !section.Groups.Any(g => g.Id == groupId)) return false;
                if (lifetime.View.GroupExpansion.TryGetValue((sectionId, groupId), out bool current) && current == expanded)
                    return true;
                lifetime.View.GroupExpansion[(sectionId, groupId)] = expanded;
                lifetime.PublishView(lifetime.Rendering.Current?.WithGroupExpansion(sectionId: sectionId, groupId: groupId, expanded));
                return true;
            }
        }
    }
}
