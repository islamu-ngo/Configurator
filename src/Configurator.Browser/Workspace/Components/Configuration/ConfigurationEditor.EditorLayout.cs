namespace Configurator.Browser.Components.Configuration;

using System.Globalization;
using System.Text.Json;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Presentation.Theming;
using Microsoft.AspNetCore.Components;

public partial class ConfigurationEditor
{
    private sealed class EditorLayout(ConfigurationEditor editor)
    {
        private bool HasSideFormNav
        {
            get
            {
                if (editor._disposed || !editor._ready || editor.CurrentForm is null || editor._activeWorkflowStage != WorkspaceStage.Configure)
                    return false;

                if (editor._navigation?.IsSettingsOpen == true)
                    return false;

                if (editor.DockLayoutState.ViewportWidth is > 0 and <= 960)
                    return false;

                if (!DefinitionEditingSupport.HasPropertyRoot(editor.CurrentForm.Definition))
                    return false;

                return ConfigurationConfigurePanel.ResolveVisibleSections(editor.CurrentForm, editor.EditorSections()).Length > 1;
            }
        }

        public int WorkspaceMinimumContentWidth
        {
            get
            {
                int contentFloor = !HasSideFormNav
                    ? DockLayoutState.DefaultMinimumContentWidth
                    : editor.Density switch
                    {
                        WorkspaceDensity.Spacious => 806,
                        WorkspaceDensity.Compact => 774,
                        WorkspaceDensity.Dense => 766,
                        _ => 790
                    };
                return editor._utilities.HasDesktopUtilityRail ? contentFloor + editor._utilities.ActiveDesktopUtilityRailWidthPx : contentFloor;
            }
        }

        public int ActiveAdvancedOptionsCount => editor.CurrentForm is null
            ? 0
            : (editor.CurrentForm.DisclosureOverride != (editor.CurrentForm.Definition.Presentation is not null ? FieldDisclosure.Essential : (FieldDisclosure?)null) ? 1 : 0)
                + (editor.NamingMode == WorkspaceNamingMode.Technical ? 1 : 0);

        public void ToggleAdvancedOptions()
        {
            editor._advancedOptionsOpen = !editor._advancedOptionsOpen;
            if (!editor._advancedOptionsOpen)
                editor._contextOpen = false;
        }
        public string OutputSelection
        {
            get
            {
                if (editor.OutputSelector is not { } selector || !editor.CurrentForm!.Validate().TryGetEffectiveValue(selector.Location, out JsonElement value)) return "-1";
                string? selected = value.GetString();
                for (int index = 0; index < selector.Options.Count; ++index)
                    if (selector.Options[index].Value == selected) return index.ToString(CultureInfo.InvariantCulture);
                return "-1";
            }
        }
        public string OutputTitle(int index) => editor.CurrentForm!.LocalizedText(DefinitionPath.FromSegments(
            ["presentation", "outputSelector", "options", index.ToString(CultureInfo.InvariantCulture), "title"]), editor.OutputSelector!.Options[index].Title)!;

        public async Task RequestOutputChangeAsync(ChangeEventArgs args)
        {
            DefinitionFormModel form = editor.CurrentForm!;
            long view = editor._viewGeneration;
            if (editor.OutputSelector is not { } selector || args.Value is not string choice
                || !int.TryParse(choice, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index < 0 || index >= selector.Options.Count) return;
            if (!await editor._transfers.ReviewTransitionAsync(selector.Options[index].Value).ConfigureAwait(continueOnCapturedContext: true))
            {
                if (ReferenceEquals(objA: form, objB: editor.CurrentForm))
                {
                    ++editor._outputChoiceKey;
                    if (view == editor._viewGeneration) editor._focus.RequestFocus(FocusTarget.Output);
                }
                return;
            }
        }
        public void ChangeDetail(ChangeEventArgs args)
        {
            switch (args.Value)
            {
                case "authored": editor.CurrentForm!.SetDisclosureOverride(null); break;
                case "essential": editor.CurrentForm!.SetDisclosureOverride(FieldDisclosure.Essential); break;
                case "guided": editor.CurrentForm!.SetDisclosureOverride(FieldDisclosure.Guided); break;
                case "advanced": editor.CurrentForm!.SetDisclosureOverride(FieldDisclosure.Advanced); break;
            }
        }
        public void OpenScopeSelector()
        {
            if (editor._activeWorkflowStage != WorkspaceStage.Configure)
            {
                editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
                editor._contextOpen = true;
                editor._focus.RequestFocus(FocusTarget.Context);
                return;
            }
            editor._contextOpen = !editor._contextOpen;
            if (editor._contextOpen) editor._focus.RequestFocus(FocusTarget.Context);
        }
        public Task ChangeNamingModeAsync(WorkspaceNamingMode mode)
        {
            editor.CurrentForm?.SetWorkspaceNamingMode(mode);
            return editor.Appearance.SetNamingModeAsync(ThemePreference.FromWorkspaceNamingMode(mode)).AsTask();
        }
        private Task ChangeDensityValueAsync(WorkspaceDensity density)
        {
            editor.CurrentForm?.SetWorkspaceDensity(density);
            return editor.Appearance.SetDensityAsync(ThemePreference.FromWorkspaceDensity(density)).AsTask();
        }
        public Task ChangeDensitySelectAsync(ChangeEventArgs args)
        {
            WorkspaceDensity target = args.Value?.ToString() switch
            {
                "spacious" => WorkspaceDensity.Spacious,
                "compact" => WorkspaceDensity.Compact,
                "dense" => WorkspaceDensity.Dense,
                _ => WorkspaceDensity.Comfortable
            };
            return ChangeDensityValueAsync(target);
        }
        public async Task SelectLayoutModeAsync(ConfigureLayoutMode layout)
        {
            if (editor._disposed || editor.CurrentForm is null) return;
            DefinitionFormModel form = editor.CurrentForm;
            if (!await editor.ResolvePendingAsync().ConfigureAwait(continueOnCapturedContext: true) || editor._disposed || !ReferenceEquals(objA: form, objB: editor.CurrentForm)) return;
            if (editor._utilities.IsDocumentUtilityOpen)
                editor._utilities.RetireAndCloseDocumentUtility();
            if (layout == ConfigureLayoutMode.AllSections)
                form.SetConfigureLayoutMode(ConfigureLayoutMode.AllSections, DefinitionEditorVisibilityPolicy.Continuous);
            else
                SwitchToSections();
            if (editor._activeWorkflowStage != WorkspaceStage.Configure)
                editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
        }

        private void SwitchToSections()
        {
            string? section = editor.LayoutMode == ConfigureLayoutMode.AllSections ? editor._configurePanel?.ActiveScrollspySectionId : null;
            if (!string.IsNullOrWhiteSpace(section))
            {
                editor._selectedSection = section;
                editor.CurrentForm?.RecordSectionOpened(section);
            }
            editor._compactShowMatchesOnly = false;
            editor.CurrentForm?.SetConfigureLayoutMode(ConfigureLayoutMode.SectionBySection);
        }

        public void ChangeExperience(ChangeEventArgs args)
        {
            if (args.Value is not string id || !editor.CurrentForm!.SelectExperience(id)) return;
            editor._selectedSection = null;
            editor._stages.SelectWorkflowStage(WorkspaceStage.Configure);
        }
    }
}
