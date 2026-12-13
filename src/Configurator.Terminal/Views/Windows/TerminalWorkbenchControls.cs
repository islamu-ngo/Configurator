namespace Configurator.Terminal.Views.Windows;

using System.Text;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Input;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Builds the workbench stages and binds buttons and keyboard shortcuts to the same actions.</summary>
internal sealed class TerminalWorkbenchControls
{
    internal TerminalWorkbenchHeader Header { get; }
    internal TerminalConfigureStage Editor { get; }
    internal TerminalReviewStage Review { get; }
    internal TerminalFilesStage Files { get; }
    internal TerminalWorkbenchFooter Footer { get; }
    internal TerminalWorkbenchCommands Commands { get; }
    internal View[] ConfigurationChoices { get; }

    internal TerminalWorkbenchControls(TerminalWindow window, TerminalWorkbenchNavigation actions,
        TerminalArtifactOperation operation, TerminalSecretBuffer secret)
    {
        Header = CreateHeader(window, actions, operation);
        ConfigurationChoices = window.Choices.CreateConfigurationChoices();
        Editor = CreateEditor(window, actions, secret);
        Review = CreateReview(window, actions);
        Commands = BindShortcuts(window, actions);
        Files = CreateFiles(window);
        Footer = new TerminalWorkbenchFooter(window.LocalizedText,
            (Key.F2, "StatusBarSections", actions.ActivateSectionsShortcut),
            (Key.F3, "StatusBarFind", actions.OpenDiscoveryDialog),
            (Key.E.WithCtrl, "StatusBarDoc", actions.OpenDocumentDialog),
            (Key.F1, "StatusBarKeys", actions.OpenShortcutsDialog),
            (Key.F10, "StatusBarClose", window.RequestStopFromSignal));
    }

    internal void Attach(TerminalWindow window)
    {
        Header.Attach(window);
        window.Add(ConfigurationChoices);
        Editor.Attach(window);
        Review.Attach(window);
        Files.Attach(window);
        window.Add(Footer.Status, Footer.Bar, Footer.SmallNotice, Header.LocalDisclosure);
    }

    private static TerminalWorkbenchHeader CreateHeader(TerminalWindow window,
        TerminalWorkbenchNavigation actions, TerminalArtifactOperation operation) =>
        new TerminalWorkbenchHeader
        {
            Configure = window.Buttons.Create("StageConfigure", x: 0, y: 0, () => window.SetStage(TerminalWorkbenchStage.Configure)),
            Review = window.Buttons.Create("StageReview", x: 16, y: 0, () => window.SetStage(TerminalWorkbenchStage.ReviewAndImport)),
            Files = window.Buttons.Create("StageFiles", x: 38, y: 0, () => window.SetStage(TerminalWorkbenchStage.FilesAndSave)),
            Profiles = window.Buttons.Create("ProfilesTask", x: 66, y: 0, window.Transitions.OpenProfiles),
            Close = window.Buttons.Create("Close", x: 57, y: 0, window.RequestStopFromSignal),
            Sections = window.Buttons.Create("Sections", x: 0, y: 1, actions.OpenSectionsModal),
            Naming = window.Buttons.Create("NamingTechnical", x: 13, y: 1, () => window.Editing.ToggleNamingMode()),
            Find = window.Buttons.Create("FindFields", x: 23, y: 1, actions.OpenDiscoveryDialog),
            Document = window.Buttons.Create("DocumentEditor", x: 33, y: 1, actions.OpenDocumentDialog),
            Undo = window.Buttons.Create("UndoAction", x: 43, y: 1, () => window.UndoLastEdit()),
            OutputTasks = window.Buttons.Create("OutputTasks", x: 0, y: 1, window.Transitions.OpenOutputTasks),
            Navigator = new TerminalSectionNavigator(operation.Form, actions.JumpToSection, window.HandleWorkbenchKey),
        };

    private static TerminalConfigureStage CreateEditor(TerminalWindow window,
        TerminalWorkbenchNavigation actions, TerminalSecretBuffer secret) =>
        new TerminalConfigureStage
        {
            Experience = window.Buttons.Create("Choose", x: 0, y: 2, window.CycleExperience),
            OptionalEditors = window.Buttons.Create("Choose", x: 0, y: 2, window.ToggleOptionalEditors),
            Locale = window.Buttons.Create("Locale", x: 0, y: 2, () => window.Editing.CycleLocale()),
            Correction = window.Buttons.Create("NextCorrection", x: 0, y: 2, window.FocusNextCorrection),
            FieldLabel = new Label { X = 0, Y = 4, Width = Dim.Fill(), Height = 1, HotKeySpecifier = (Rune)0xffff },
            Help = new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Auto(DimAutoStyle.Text, 1), HotKeySpecifier = (Rune)0xffff },
            Value = new TextField { X = 0, Y = 8, Width = Dim.Fill(), Height = 1 },
            Masked = new SecretTextField(secret) { X = 0, Y = 8, Width = Dim.Fill(), Height = 1, Visible = false },
            PreviousField = window.Buttons.Create("Previous", x: 0, y: 9, () => window.MoveField(-1)),
            NextField = window.Buttons.Create("Next", x: 0, y: 9, () => window.MoveField(1)),
            ApplyField = window.Buttons.Create("ApplyField", x: 0, y: 9, () => { if (window.CommitField()) window.ShowField(); }),
            Choice = window.Buttons.Create("Choose", x: 0, y: 9, actions.CycleChoice),
            ChoiceList = window.Buttons.Create("ChoiceList", x: 0, y: 9, actions.OpenChoiceDialog),
            SupplyContainer = window.Buttons.Create("SupplyContainer", x: 0, y: 10, () => window.Editing.SupplyContainer()),
            ClearContainer = window.Buttons.Create("ClearContainer", x: 0, y: 10, () => window.Editing.ClearContainer()),
            AddItem = window.Buttons.Create("AddItem", x: 0, y: 10, () => window.Editing.AddItem()),
            SetNull = window.Buttons.Create("SetNull", x: 0, y: 10, () => window.Editing.EditTyped(TerminalFieldAction.SetNull)),
            Reset = window.Buttons.Create("ResetValue", x: 0, y: 10, () => window.Editing.EditTyped(TerminalFieldAction.Reset)),
            Suggest = window.Buttons.Create("ApplySuggestion", x: 0, y: 10, () => window.Editing.EditTyped(TerminalFieldAction.Suggest)),
            ReuseValue = window.Buttons.Create("ReuseValue", x: 0, y: 10, window.Transitions.ReviewInlineTransfer),
            GenerateSecret = window.Buttons.Create("GenerateSecret", x: 0, y: 11, window.Secrets.GenerateSecret),
            SecretOptions = window.Buttons.Create("SecretOptions", x: 0, y: 11, window.OpenSecretGenerator),
            RevealSecret = window.Buttons.Create("ShowSecret", x: 0, y: 11, window.ToggleSecretVisibility),
            CopySecret = window.Buttons.Create("CopySecret", x: 0, y: 11, window.CopySecret),
            HelpPane = new View
            {
                X = 0,
                Y = 5,
                Width = Dim.Fill(),
                Height = 3,
                CanFocus = true
            },
            PreviousItem = window.Buttons.Create("PreviousItem", x: 0, y: 11, () => window.Editing.MoveItem(-1)),
            NextItem = window.Buttons.Create("NextItem", x: 0, y: 11, () => window.Editing.MoveItem(1)),
            RemoveItem = window.Buttons.Create("RemoveItem", x: 0, y: 11, () => window.Editing.RemoveItem()),
            ItemNull = window.Buttons.Create("ItemNull", x: 0, y: 12, () => window.Editing.EditTyped(TerminalFieldAction.SetItemNull)),
            ItemSuggestion = window.Buttons.Create("ItemSuggestion", x: 0, y: 12, () => window.Editing.EditTyped(TerminalFieldAction.SuggestItem)),
        };

    private static TerminalReviewStage CreateReview(TerminalWindow window, TerminalWorkbenchNavigation actions) =>
        new TerminalReviewStage
        {
            Summary = new Label { X = 0, Y = 2, Width = Dim.Fill(), Height = 1, HotKeySpecifier = (Rune)0xffff },
            Jump = window.Buttons.Create("NextCorrection", x: 0, y: 3, window.FocusNextCorrection),
            Find = window.Buttons.Create("FindFields", x: 22, y: 3, actions.OpenDiscoveryDialog),
            ArtifactLabel = new Label { X = 0, Y = 5, Width = Dim.Fill(), Height = 2, HotKeySpecifier = (Rune)0xffff },
            Artifact = window.Buttons.Create("Artifact", x: 0, y: 7, window.Import.CycleArtifact),
            SelectOutput = window.Buttons.Create("SelectOutput", x: 22, y: 7, window.Import.ToggleOutput),
            Comparison = new Label { X = 0, Y = 9, Width = Dim.Fill(), Height = 3, HotKeySpecifier = (Rune)0xffff },
            FileLabel = new Label { X = 0, Y = 12, Text = window.LocalizedText("ImportFile"), HotKeySpecifier = (Rune)0xffff },
            ImportPath = new TextField { X = 18, Y = 12, Width = Dim.Fill(), Height = 1 },
            Import = window.Buttons.Create("ImportSelected", x: 0, y: 13, window.ImportSelected),
            FillImport = window.Buttons.Create("FillFields", x: 20, y: 13, window.Import.FillFields),
            NextFinding = window.Buttons.Create("NextFinding", x: 40, y: 13, window.NextComparisonFinding),
        };

    private TerminalWorkbenchCommands BindShortcuts(TerminalWindow window, TerminalWorkbenchNavigation actions) =>
        new TerminalWorkbenchCommands(Editor.Value, Editor.Masked, Review.ImportPath)
        {
            Undo = window.UndoLastEdit,
            Help = actions.OpenShortcutsDialog,
            Sections = actions.ActivateSectionsShortcut,
            Find = actions.OpenDiscoveryDialog,
            NextError = () => window.Editing.JumpToNextActionable(TerminalCorrectionTarget.Error),
            NextRequired = () => window.Editing.JumpToNextRequired(),
            NextUnvisited = () => window.Editing.JumpToNextUnvisited(),
            Close = window.RequestStopFromSignal,
            Document = actions.OpenDocumentDialog,
            Profiles = window.Transitions.OpenProfiles,
            ToggleReviewed = () => window.Editing.ToggleCurrentSectionReviewed(),
            Move = delta => window.Editing.MoveField(delta, focusInput: false),
            MoveToBoundary = boundary => window.Editing.MoveToSlotBoundary(boundary)
        };

    private static TerminalFilesStage CreateFiles(TerminalWindow window) =>
        new TerminalFilesStage
        {
            Summary = new Label { X = 0, Y = 2, Width = Dim.Fill(), Height = 2, Text = window.LocalizedText("FilesStageSummary"), HotKeySpecifier = (Rune)0xffff },
            Validate = window.Buttons.Create("ValidateDraft", x: 0, y: 5, window.Validate),
            Prepare = window.Buttons.Create("PreparePreview", x: 20, y: 5, window.Prepare),
            Save = window.Buttons.Create("SaveProtected", x: 40, y: 5, window.Save),
            ClearPrivate = window.Buttons.Create("ClearPrivate", x: 0, y: 7, window.ClearPrivateState),
            NextOutcome = window.Buttons.Create("NextOutcome", x: 0, y: 9, window.Publication.NextOutcome),
            NextAttempt = window.Buttons.Create("NextAttempt", x: 24, y: 9, window.Publication.NextAttempt),
            Receipt = new Label { X = 0, Y = 11, Width = Dim.Fill(), Height = 4, HotKeySpecifier = (Rune)0xffff },
            NextActions = new Label { Width = Dim.Fill(), Height = 2, HotKeySpecifier = (Rune)0xffff },
        };
}
