namespace Configurator.Terminal.Views.Windows;

using System.Drawing;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Lifetime;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Presenters;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

// The native instrumentation build contributes probe accessors from eng/configurator.
internal sealed partial class TerminalWindow : Window
{
    internal const int MinimumTerminalWidth = 76;
    internal const int MinimumTerminalHeight = 20;
    internal const int SidebarBreakpointWidth = 88;

    private readonly IApplication _application;
    private readonly PresentationWorkspace _workspace;
    private readonly DefinitionProfileActions? _profiles;
    private readonly TerminalArtifactOperation _operation;
    private readonly TerminalFieldDraft _draft;
    internal TextField Feedback => Controls.Footer.Status;

    private TerminalWorkbenchStage _stage = TerminalWorkbenchStage.Configure;
    private readonly TerminalWorkbenchNavigation _actions;
    internal TerminalWorkbenchButtons Buttons { get; }
    private string _statusKey = "Ready";
    private DefinitionDiagnostic[] _statusDiagnostics = [];

    internal TerminalWorkbenchLifetime Lifetime { get; }
    internal TerminalWorkbenchImport Import { get; }
    internal TerminalWorkbenchPublication Publication { get; }
    internal TerminalWorkbenchSecrets Secrets { get; }
    internal TerminalWorkbenchEditing Editing { get; }
    internal TerminalWorkbenchTransitions Transitions { get; }
    internal TerminalConfigurationChoices Choices { get; }
    internal TerminalWorkbenchControls Controls { get; }
    internal TerminalWorkbenchPresentation Presentation { get; }
    internal TerminalWorkbenchViewport WorkbenchViewport { get; }
    internal TerminalArtifactOperation Operation => _operation;
    internal bool TooSmall => WorkbenchViewport.TooSmall;
    internal bool SidebarVisible => WorkbenchViewport.SidebarVisible;

#if CONFIGURATOR_NATIVE_IMPORT_PROBE
    internal TextField ProbeStatusView => Controls.Footer.Status;
    internal int ProbeOwnerGeneration => Lifetime.Generation;
    internal delegate void ProbeStatusChanged(int sequence, int generation, bool progress);
    internal event ProbeStatusChanged? ProbeStatusMutation;
    private int _probeStatusMutation;

    internal void ObserveProbeStatusMutation(bool progress) =>
        ProbeStatusMutation?.Invoke(sequence: ++_probeStatusMutation, generation: Lifetime.Generation, progress);
#endif

    internal TerminalWindow(IApplication application, PresentationWorkspace workspace,
        TerminalArtifactOperation operation, TerminalSecretBuffer secret,
        Func<string, CancellationToken, Task<ReadOnlyMemory<byte>>>? readImport = null,
        Action<Action>? dispatch = null, TimeProvider? timeProvider = null,
        Func<CancellationToken, ValueTask>? cooperativeYield = null, DefinitionProfileActions? profiles = null)
    {
        _application = application;
        _workspace = workspace;
        _operation = operation;
        _profiles = profiles;
        Action<Action> post = dispatch ?? application.Invoke;
        Lifetime = new(this, application, workspace, operation, secret, post, timeProvider ?? TimeProvider.System,
            readImport, cooperativeYield ?? YieldToApplicationAsync);
        Import = new(this, Lifetime.Imports, operation);
        Lifetime.Imports.Settled += Import.ImportSettled;
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        if (Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_MODE") == "preparation"
            || Environment.GetEnvironmentVariable("CONFIGURATOR_NATIVE_PROBE_INPUT") is { Length: > 0 })
            _application.Invoke(() => Configurator.Engineering.MeasureNativeImportComparison.Attach(this));
#endif
        var navigation = new TerminalEditorNavigation(operation.Form);
        Title = LocalizedText("WindowTitle");
        Width = Dim.Fill();
        Height = Dim.Fill();
        SetContentHeight(25);
        ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
        Buttons = new(this, ExecuteButton);
        _actions = new(this, application, operation, navigation);
        Choices = new(this, operation, navigation);
        Transitions = new(this, operation, navigation, _application, _profiles, post);
        Secrets = new(this, application, operation, navigation, secret);
        Publication = new(this, operation, workspace);
        Controls = new(this, _actions, operation, secret);
        _draft = new TerminalFieldDraft(navigation, Controls.Editor.Value, Controls.Editor.Masked, secret);
        Presentation = new(this, Controls, operation, navigation, secret, _draft);
        WorkbenchViewport = new(this, Controls, operation, navigation);
        Editing = new(this, operation, _draft, navigation, Lifetime.Imports, Presentation, WorkbenchViewport);
        AttachWorkbench();
        BindEvents();
        Presentation.RefreshModeAndNamingLabels();
        Presentation.ShowArtifact();
        ShowField();
    }

    private void AttachWorkbench()
    {
        FocusedChanged += (_, _) => WorkbenchViewport.RevealFocusedControl();
        if (_operation.LocalWorkspace is not null) Controls.Header.Profiles.Enabled = false;
        Presentation.UpdateLocalDisclosure();
        Controls.Header.Undo.Enabled = _operation.Form.CanUndo;
        Buttons.RegisterLabels(Controls);
        Controls.Attach(this);
    }

    private void BindEvents()
    {
        Controls.Editor.Value.ValueChanged += (_, _) => Editing.EditorChanged();
        Controls.Editor.Value.KeyDown += (_, key) =>
        {
            if (!TooSmall && key == Key.Z.WithCtrl && UndoLastEdit())
                key.Handled = true;
        };
        Controls.Editor.Masked.SensitiveInputChanged += (_, _) => Editing.EditorChanged();
        Controls.Editor.Masked.InputRejected += (_, _) => Status("InvalidSecret");
        Controls.Editor.Masked.SensitiveCommandBlocked += (_, _) => Status("SecretCommandsDisabled");
        Controls.Review.ImportPath.ValueChanged += (_, _) =>
        {
            if (!Editing.Loading) Import.CancelImport();
            RefreshCommands();
        };
        Lifetime.BindEvents(WorkbenchViewport);
    }

    internal int ExitCode { get; set; } = 4;
    internal string StatusText => Controls.Footer.Status.Text;
    internal string? StatusCode { get; set; }
    internal string HelpText => Controls.Editor.Help.Text;
    internal string FieldText => Controls.Editor.FieldLabel.Text;
    internal SecretTextField MaskedInput => Controls.Editor.Masked;
    internal TextField PublicInput => Controls.Editor.Value;
    internal TextField ImportPathInput => Controls.Review.ImportPath;
    internal View HelpPane => Controls.Editor.HelpPane;
    internal TerminalSectionNavigator SectionNavigator => Controls.Header.Navigator;
    internal TerminalWorkbenchStage ActiveStage => _stage;
    internal Task ImportCompletion => Lifetime.Imports.Completion;
    internal bool IsImportBusy => Lifetime.Imports.IsBusy;
    internal Task ShutdownCompletion => Lifetime.Shutdown;
    internal Task SaveCompletion => Publication.SaveCompletion;
    internal Task PreparationCompletion => Publication.PreparationCompletion;

    internal Task SecretCompletion => Secrets.SecretCompletion;
    internal void ClearPrivateState() => Lifetime.ClearPrivateState();
    internal void RequestStopFromSignal() => Lifetime.RequestStopFromSignal();
    internal void Prepare() => Publication.Prepare();
    internal void Save() => Publication.Save();
    internal void PresentReceipt(ProtectedArtifactPublicationReceipt receipt) => Publication.PresentReceipt(receipt);
    internal void ImportSelected() => Import.ImportSelected();
    internal void NextComparisonFinding() => Import.NextComparisonFinding();
    internal void CancelImport() => Import.CancelImport();
    internal static ValueTask YieldToApplicationAsync(CancellationToken cancellationToken) =>
        TerminalWorkbenchImport.YieldToApplicationAsync(cancellationToken);

    internal void ToggleSecretVisibility() => Secrets.ToggleSecretVisibility();
    internal void CopySecret() => Secrets.CopySecret();
    internal void OpenSecretGenerator() => Secrets.OpenSecretGenerator();
    internal Task GenerateSecretAsync(DefinitionPath path, char[]? input = null) => Secrets.GenerateSecretAsync(path, input);

    internal bool CommitField() => Editing.CommitField();
    internal void MoveField(int delta) => Editing.MoveField(delta);
    internal void CycleExperience() => Editing.CycleExperience();
    internal void ToggleOptionalEditors() => Editing.ToggleOptionalEditors();
    internal void FocusNextCorrection() => Editing.FocusNextCorrection();
    internal void FocusSlotPath(DefinitionPath path) => Editing.FocusSlotPath(path);
    internal void FocusInput() => Editing.FocusInput();
    internal void ShowField(bool preserveLocation = true) => Editing.ShowField(preserveLocation);
    internal bool UndoLastEdit() => Editing.UndoLastEdit();
    internal void Validate() => Editing.Validate();

    internal string LocalizedText(string key) => TerminalStrings.Get(key: key, locale: _operation.Form.Locale);
    internal string LocalizedNumber(int value) => value.ToString(TerminalStrings.Culture(_operation.Form.Locale));

    internal void SetStage(TerminalWorkbenchStage stage)
    {
        if (_stage == stage) return;
        CommitField();
        _stage = stage;
        WorkbenchViewport.SetEditorVisibility();
        RefreshCommands();
        if (_stage == TerminalWorkbenchStage.Configure) FocusInput();
    }

    internal void JumpToSection(string sectionId) => _actions.JumpToSection(sectionId);

    protected override bool OnKeyDown(Key key) =>
        HandleWorkbenchKey(key) || base.OnKeyDown(key);

    internal bool HandleWorkbenchKey(Key key) =>
        Lifetime.IsInteractive && !TooSmall && Controls.Commands.TryExecute(key, _stage, Focused ?? MostFocused);

    internal void RefreshLocale()
    {
        if (Buttons.RenderedLocale == _operation.Form.Locale) return;
        bool refreshStatus = Controls.Footer.Status.Text == RenderStatus(Buttons.RenderedLocale ?? _operation.Form.Locale);
        Buttons.Refresh(_operation.Form.Locale, Controls);
        Presentation.RefreshModeAndNamingLabels();
        Controls.Header.Navigator.Refresh();
        Presentation.UpdateLocalDisclosure();
        if (Publication.Receipt is not null) Publication.UpdatePublication();
        else if (refreshStatus) Status(_statusKey, _statusDiagnostics);
        Presentation.ShowArtifact();
        WorkbenchViewport.LayoutCurrentStage();
    }

    private void ExecuteButton(string key, Action action)
    {
        if (Lifetime.IsClosing) return;
        if (key != "RemoveItem") _draft.CancelRemoval();
        action();
    }

    private string RenderStatus(string locale) =>
        TerminalDisplayText.Status(key: _statusKey, locale: locale, _statusDiagnostics);

    internal void Status(string key, IEnumerable<DefinitionDiagnostic>? diagnostics = null)
    {
        _statusDiagnostics = diagnostics?.Distinct().ToArray() ?? [];
        StatusCode = _statusDiagnostics.FirstOrDefault()?.Code;
        _statusKey = key;
        Controls.Footer.Status.Text = RenderStatus(_operation.Form.Locale);
        Controls.Footer.Status.ClearHistoryChanges();
        Controls.Footer.Status.SetNeedsDraw();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        ObserveProbeStatusMutation(key is "Preparing" or "Writing");
#endif
    }

    internal void RefreshCommands()
    {
        Choices.RefreshConfigurationChoices();
        Presentation.RefreshCommands(Publication.Available);
    }

    internal void ApplyViewportPolicy(Size size)
    {
        WorkbenchViewport.UpdateSize(size);
        Controls.Files.NextOutcome.Enabled = Publication.Receipt is { Outcomes.Count: > 1 };
        Controls.Files.NextAttempt.Enabled = Publication.Receipt is not null;
        if (_operation.Form.ImportComparison is null) Presentation.ShowHelp(WorkbenchViewport);
        else Import.ShowComparison();
        WorkbenchViewport.SetEditorVisibility();
        RefreshCommands();
        WorkbenchViewport.RevealFocusedControl();
    }

    protected override bool OnIsRunningChanging(bool oldIsRunning, bool newIsRunning)
    {
        if (!newIsRunning && !Lifetime.AllowStop && !Lifetime.IsDisposed)
        {
            RequestStopFromSignal();
            return !Lifetime.AllowStop;
        }
        return base.OnIsRunningChanging(oldIsRunning: oldIsRunning, newIsRunning: newIsRunning);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Lifetime.Dispose();
        base.Dispose(disposing);
    }
}
