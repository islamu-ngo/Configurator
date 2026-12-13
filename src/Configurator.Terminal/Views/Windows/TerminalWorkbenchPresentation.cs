namespace Configurator.Terminal.Views.Windows;

using System.Drawing;
using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.Text;
using global::Terminal.Gui.ViewBase;

/// <summary>Renders form state, output eligibility and command availability across the workbench.</summary>
internal sealed class TerminalWorkbenchPresentation(TerminalWindow window, TerminalWorkbenchControls controls,
    TerminalArtifactOperation operation, TerminalEditorNavigation navigation, TerminalSecretBuffer secret, TerminalFieldDraft draft)
{
    private TerminalFieldEditor.Slot? CurrentSlot => navigation.Current;

    internal void RefreshCommands(bool available)
    {
        controls.Header.Undo.Enabled = available && operation.Form.CanUndo;
        controls.Header.OutputTasks.Enabled = controls.Editor.ReuseValue.Enabled = available;
        RefreshFiles(available);
        RefreshImport(available);
        RefreshSecrets(available);
    }

    private void RefreshFiles(bool available)
    {
        var proposals = operation.Form.OutputWorkflow.ProposedNextActions;
        controls.Files.NextActions.Text = proposals.Count == 0 ? string.Empty : TerminalDisplayText.SingleLine(
            PresentationStrings.Get(key: "NextActionsTitle", locale: operation.Form.Locale) + ": "
            + string.Join("; ", proposals.Select(action => action.Title)) + " | " + window.LocalizedText("OutputTasks"));
        controls.Files.NextActions.Visible = !window.TooSmall && window.ActiveStage == TerminalWorkbenchStage.FilesAndSave && proposals.Count > 0;
        controls.Files.Save.Enabled = available && window.Publication.Presenter.CanSave;
        controls.Files.Prepare.Enabled = available;
    }

    private void RefreshImport(bool available)
    {
        bool hasPath = !string.IsNullOrWhiteSpace(controls.Review.ImportPath.Text);
        bool canImport = available && operation.EligibleArtifacts.Count > 0;
        controls.Review.Import.Enabled = canImport && hasPath;
        controls.Review.FillImport.Enabled = canImport && window.Import.Comparison.CanFill(pending: draft.Pending, hasPath: hasPath);
        controls.Review.NextFinding.Enabled = available && operation.Form.ImportComparison is { Findings.Count: > 0 };
    }

    private void RefreshSecrets(bool available)
    {
        controls.Editor.GenerateSecret.Enabled = available && CurrentSlot is not null && operation.Form.CanGenerateSecret(
            TerminalFieldEditor.EditLocation(CurrentSlot, navigation.ItemIndex));
        controls.Editor.GenerateSecret.Text = window.LocalizedText(secret.Count > 0 ? "RegenerateSecret" : "GenerateSecret");
        controls.Editor.SecretOptions.Enabled = controls.Editor.GenerateSecret.Enabled && CurrentSlot is not null && TerminalConfigureStage.HasConfigurableSecretOptions(CurrentSlot);
        controls.Editor.RevealSecret.Enabled = available && secret.Count > 0;
        controls.Editor.CopySecret.Enabled = available && secret.Count > 0;
    }

    internal void RefreshModeAndNamingLabels()
    {
        controls.Header.Naming.Text = window.LocalizedText(operation.Form.WorkspaceNamingMode == WorkspaceNamingMode.Humanized
            ? "NamingTechnical"
            : "NamingHumanized");
    }

    internal void UpdateLocalDisclosure()
    {
        if (operation.LocalWorkspace is not { } local) return;
        var origin = local.Origin;
        string dialect = origin.Dialect == Configurator.Core.Dotenv.EnvironmentDestinationDialect.Compose ? "compose" : "docker-run";
        string summary = string.Format(TerminalStrings.Culture(operation.Form.Locale), window.LocalizedText("EnvSchemaOrigin"),
            arg0: $"\u2066{dialect}\u2069", arg1: origin.UninitializedManualInputs, arg2: origin.Losses.Sum(loss => loss.Count));
        controls.Header.LocalDisclosure.Text = window.LocalizedText("EnvSchemaDisclosure") + "\n" + summary;
        controls.Header.LocalDisclosure.Height = 2;
    }

    internal void ShowArtifact()
    {
        var artifact = operation.EligibleArtifacts.SingleOrDefault(item => item.Id == operation.ArtifactId);
        if (artifact is null) { controls.Review.ArtifactLabel.Text = window.LocalizedText("InvalidOutput"); return; }
        int artifactIndex = operation.Form.Definition.Artifacts.ToList().IndexOf(artifact);
        string? title = operation.Form.LocalizedText(DefinitionPath.FromSegments(["artifacts",
            artifactIndex.ToString(CultureInfo.InvariantCulture), "title"]), artifact.Title);
        controls.Review.ArtifactLabel.Text = TerminalDisplayText.SingleLine($"{title} | "
            + $"{(operation.CurrentArtifactSelected ? window.LocalizedText("Selected") : window.LocalizedText("NotSelected"))} "
            + $"{window.LocalizedNumber(operation.SelectedArtifactIds.Count)}/{window.LocalizedNumber(operation.EligibleArtifacts.Count)} | "
            + $"{artifact.FileName} | {artifact.Format.ToToken()} | {artifact.ApplySemantics.ToToken()} | {artifact.Restart.ToToken()}");
    }

    internal void ShowExperience()
    {
        var experience = operation.Form.DisplayExperiences.Single(item => item.Id == operation.Form.SelectedExperienceId);
        controls.Editor.Experience.Text = TerminalDisplayText.SingleLine(experience.Title);
        controls.Editor.Experience.Enabled = operation.Form.Experiences.Count > 1;
        controls.Editor.OptionalEditors.Text = operation.Form.OptionalEditorsExpanded
            ? window.LocalizedText("DefaultDisclosure") : window.LocalizedText("OptionalEditors");
        controls.Editor.Locale.Text = window.LocalizedText("Locale") + ": " + operation.Form.Locale + " (" + operation.Form.Direction + ")";
        controls.Editor.Locale.Enabled = operation.Form.Definition.Locales.Count > 1;
        bool rtl = operation.Form.Direction == "rtl";
        // Align RTL metadata without reversing Latin fallback or technical text.
        controls.Editor.FieldLabel.TextDirection = controls.Editor.Help.TextDirection = controls.Editor.Experience.TextDirection = TextDirection.LeftRight_TopBottom;
        controls.Editor.FieldLabel.TextAlignment = controls.Editor.Help.TextAlignment = controls.Editor.Experience.TextAlignment = rtl ? Alignment.End : Alignment.Start;
    }

    internal void ShowFieldLabel(TerminalFieldEditor.Slot[] visibleSlots)
    {
        if (CurrentSlot is null)
        {
            controls.Editor.FieldLabel.Text = window.LocalizedText("NoFields");
            return;
        }
        controls.Editor.FieldLabel.Text = TerminalDisplayText.SingleLine(TerminalFieldLabel.Render(CurrentSlot, operation.Form, visibleSlots,
            fieldIndex: navigation.FieldIndex, itemIndex: navigation.ItemIndex, controls.Editor.Value.Text, window.LocalizedNumber, window.LocalizedText));
    }

    internal void ShowHelp(TerminalWorkbenchViewport viewport)
    {
        string text = TerminalFieldHelp.Render(CurrentSlot, navigation.ItemIndex);
        string safeText = string.Join('\n', text.Replace(oldValue: "\r\n", newValue: "\n", StringComparison.Ordinal).Split('\n').Select(TerminalDisplayText.SingleLine));
        int totalWidth = window.Viewport.Width > 0 ? window.Viewport.Width : viewport.LastViewportSize.Width;
        int contentWidth = Math.Max(val1: 20, val2: totalWidth - (viewport.SidebarVisible ? 35 : 2));
        IReadOnlyList<string> wrapped = TerminalStrings.WrapLines(safeText, contentWidth);
        controls.Editor.Help.Text = safeText;
        controls.Editor.HelpPane.SetContentSize(new Size(width: contentWidth, height: Math.Max(val1: 1, val2: wrapped.Count)));
        if (controls.Editor.HelpPane.Viewport.Y > 0) controls.Editor.HelpPane.ScrollVertical(-controls.Editor.HelpPane.Viewport.Y);
    }
}
