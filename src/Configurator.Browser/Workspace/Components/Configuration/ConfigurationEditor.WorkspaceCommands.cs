namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Services;
using Configurator.Browser.Services.Docking;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

public partial class ConfigurationEditor
{
    private sealed class WorkspaceCommands(ConfigurationEditor editor)
    {
        private bool _suppressUndoToast;
        private long _lastToastRevision = -1;
        public Task HandleWorkspaceKeyAsync(KeyboardEventArgs args)
        {
            if (args.AltKey) return Task.CompletedTask;
            if (args.CtrlKey || args.MetaKey) return HandleShortcutAsync(args);
            return args.Key switch
            {
                "F2" => editor._utilities.ToggleWorkspaceUtilityAsync(WorkspaceUtilityKind.Inspector),
                "F7" => editor._stages.JumpToNextErrorAsync(),
                "F8" => editor._stages.JumpToNextRequiredAsync(),
                "F9" => editor._stages.JumpToNextUnvisitedAsync(),
                "/" => OpenSearchAsync(),
                "?" => OpenShortcutsHelpAsync(),
                _ => Task.CompletedTask
            };
        }

        private Task HandleShortcutAsync(KeyboardEventArgs args)
        {
            if (string.Equals(a: args.Key, b: "k", StringComparison.OrdinalIgnoreCase))
                return args.ShiftKey ? ToggleNamingModeAsync() : OpenSearchAsync();

            if (string.Equals(a: args.Key, b: "z", StringComparison.OrdinalIgnoreCase))
            {
                if (args.ShiftKey) PerformRedo();
                else PerformUndo();
            }
            else if (!args.ShiftKey && string.Equals(a: args.Key, b: "y", StringComparison.OrdinalIgnoreCase))
                PerformRedo();
            return Task.CompletedTask;
        }

        private Task OpenSearchAsync()
        {
            editor._search?.RequestOpen(editor, editor._searchLease);
            return Task.CompletedTask;
        }

        private Task ToggleNamingModeAsync() =>
            editor._layout.ChangeNamingModeAsync(editor.NamingMode == WorkspaceNamingMode.Technical
                ? WorkspaceNamingMode.Humanized : WorkspaceNamingMode.Technical);

        public void NotifyUndoAvailable(DefinitionFormModel form)
        {
            if (_suppressUndoToast || !form.CanUndo || _lastToastRevision == form.InputRevision ||
                !IsUndoToastAction(label: form.LastUndoLabel, locale: form.Locale)) return;
            _lastToastRevision = form.InputRevision;
            ShowUndoSnackbar(form, form.LastUndoLabel!);
        }

        public void OnFieldFocused(DefinitionPath path)
        {
            if (editor._disposed) return;
            bool changed = !Equals(objA: editor._inspectedPath, objB: path);
            editor._inspectedPath = path;
            if (editor._utilities.IsInspectorUtilityOpen && changed)
                _ = editor.InvokeAsync(editor.StateHasChanged);
        }

        public void PerformUndo()
        {
            if (editor._disposed || editor.CurrentForm is null || !editor.CurrentForm.CanUndo) return;
            _suppressUndoToast = true;
            try
            {
                if (editor.CurrentForm.Undo())
                    editor.Snackbar.RemoveByKey("workspace-undo");
            }
            finally { _suppressUndoToast = false; }
        }

        public void PerformRedo()
        {
            if (editor._disposed || editor.CurrentForm is null || !editor.CurrentForm.CanRedo) return;
            _suppressUndoToast = true;
            try
            {
                if (editor.CurrentForm.Redo())
                    editor.Snackbar.RemoveByKey("workspace-undo");
            }
            finally { _suppressUndoToast = false; }
        }

        private static bool IsUndoToastAction(string? label, string locale) => !string.IsNullOrEmpty(label) && (
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionOmit", locale: locale), StringComparison.Ordinal) ||
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionReset", locale: locale), StringComparison.Ordinal) ||
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionRemoveItem", locale: locale), StringComparison.Ordinal) ||
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionChangeVariant", locale: locale), StringComparison.Ordinal) ||
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionDocument", locale: locale), StringComparison.Ordinal) ||
            string.Equals(a: label, b: PresentationStrings.Get(key: "UndoActionImport", locale: locale), StringComparison.Ordinal));

        private void ShowUndoSnackbar(DefinitionFormModel form, string label)
        {
            editor.Snackbar.RemoveByKey("workspace-undo");
            string undoText = editor.UiText("UndoAction");
            editor.Snackbar.Add(builder =>
            {
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, name: "class", value: "workspace-undo-toast");
                builder.OpenElement(2, "span");
                builder.AddContent(3, label);
                builder.CloseElement();
                builder.OpenElement(4, "button");
                builder.AddAttribute(5, name: "type", value: "button");
                builder.AddAttribute(6, name: "class", value: "button button--secondary");
                builder.AddAttribute(7, name: "data-snackbar-undo", value: "");
                builder.AddAttribute(8, "onclick", EventCallback.Factory.Create(editor, () =>
                {
                    if (!editor._disposed && ReferenceEquals(objA: form, objB: editor.CurrentForm))
                        PerformUndo();
                }));
                builder.AddContent(9, undoText);
                builder.CloseElement();
                builder.CloseElement();
            }, MudBlazor.Severity.Info, options => { options.RequireInteraction = false; }, "workspace-undo");
        }

        public Task OpenShortcutsHelpAsync()
        {
            if (editor._disposed || editor.CurrentForm is null) return Task.CompletedTask;
            var parameters = new MudBlazor.DialogParameters
            {
                [nameof(KeyboardShortcutsDialog.Locale)] = editor.CurrentForm.Locale
            };
            return editor.Dialogs.ShowAsync<KeyboardShortcutsDialog>(
                editor.UiText("ShortcutsTitle"), parameters, DialogOptionsFactory.Standard());
        }

        public async Task ExecuteCommandAsync(WorkspaceCommandDescriptor command)
        {
            if (editor._disposed || editor.CurrentForm is null) return;
            switch (command.Id)
            {
                case WorkspaceCommandId.Undo: PerformUndo(); break;
                case WorkspaceCommandId.Redo: PerformRedo(); break;
                case WorkspaceCommandId.ToggleNamingMode:
                    await ToggleNamingModeAsync().ConfigureAwait(continueOnCapturedContext: true);
                    break;
                default:
                    await ExecuteNavigationCommandAsync(command.Id).ConfigureAwait(continueOnCapturedContext: true);
                    break;
            }
        }

        private Task ExecuteNavigationCommandAsync(WorkspaceCommandId command) => command switch
        {
            WorkspaceCommandId.SwitchToSectionBySection => editor._layout.SelectLayoutModeAsync(ConfigureLayoutMode.SectionBySection),
            WorkspaceCommandId.SwitchToAllSections => editor._layout.SelectLayoutModeAsync(ConfigureLayoutMode.AllSections),
            WorkspaceCommandId.SwitchToReview => editor._stages.RequestWorkflowStageAsync(WorkspaceStage.Review),
            WorkspaceCommandId.SwitchToFiles => editor._stages.RequestWorkflowStageAsync(WorkspaceStage.Files),
            _ => ExecuteUtilityCommandAsync(command)
        };

        private Task ExecuteUtilityCommandAsync(WorkspaceCommandId command) => command switch
        {
            WorkspaceCommandId.ToggleInspector => editor._utilities.ToggleWorkspaceUtilityAsync(WorkspaceUtilityKind.Inspector),
            WorkspaceCommandId.OpenDocumentEditor => editor._utilities.OpenWorkspaceUtilityAsync(WorkspaceUtilityKind.DocumentJson),
            WorkspaceCommandId.OpenShortcutsHelp => OpenShortcutsHelpAsync(),
            WorkspaceCommandId.JumpToNextError => editor._stages.JumpToNextErrorAsync(),
            WorkspaceCommandId.JumpToNextRequired => editor._stages.JumpToNextRequiredAsync(),
            WorkspaceCommandId.JumpToNextUnvisited => editor._stages.JumpToNextUnvisitedAsync(),
            _ => Task.CompletedTask
        };
    }
}
