namespace Configurator.Desktop.NativeHost;

using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Items;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal static partial class Program
{
    private static async Task LoadAsync(MainWindow window, DesktopShellViewModel shell, string path, bool success)
    {
        bool hadWorkspace = shell.Workspace.Form is not null;
        var current = shell.Workspace.Form;
        var preparation = shell.Publisher.Preparation;
        shell.StartFreshTaskCommand.Execute(null);
        var pathInput = window.GetNamedControl<TextBox>("DefinitionPath");
        pathInput.Text = string.Empty;
        pathInput.Text = path;
        var confirm = shell.ConfirmWorkspaceDiscard;
        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        try
        {
            await ActionAsync(window, shell, "LoadDefinition", () => success ?
                shell.Status == "definition-loaded" && !ReferenceEquals(objA: current, objB: shell.Workspace.Form) :
                shell.Status.StartsWith("definition-invalid", StringComparison.Ordinal) || shell.Status == "definition-unreadable").ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { shell.ConfirmWorkspaceDiscard = confirm; }
        Require(success
            ? shell.Workspace.Form is not null && !shell.Publisher.CanSave
            : (shell.Workspace.Form is not null) == hadWorkspace && ReferenceEquals(objA: current, objB: shell.Workspace.Form) &&
                ReferenceEquals(objA: preparation, objB: shell.Publisher.Preparation), "definition-admission");
        if (success)
            Require(shell.Workspace.Form!.SelectLocale(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
                "native-workspace-locale");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
    }

    private static async Task PrepareBundleAsync(MainWindow window, DesktopShellViewModel shell)
    {
        Review(window, shell);
        Click(window.GetNamedControl<Button>("PrepareSelection"));
        await shell.Publisher.PrepareSelectionCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        Require(!shell.IsBusy, "bundle-preparation-owner-not-released");
    }

    private static async Task PrepareAsync(MainWindow window, DesktopShellViewModel shell)
    {
        Review(window, shell);
        await ActionAsync(window, shell, "PrepareSelection", () => (shell.Publisher.CanSave && shell.Status.StartsWith("artifact-ready:", StringComparison.Ordinal)) ||
            shell.Status.StartsWith("validation-invalid", StringComparison.Ordinal)).ConfigureAwait(continueOnCapturedContext: true);
        Require(shell.Publisher.CanSave, "prepare-failed:" + shell.Status);
    }

    private static async Task ActionAsync(MainWindow window, DesktopShellViewModel shell, string button, Func<bool> finished)
    {
        if (button is "Import" or "SaveSelection" or "PrepareSelection")
            Review(window, shell, button == "Import");
        await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (finished()) completion.TrySetResult();
        }
        shell.PropertyChanged += Changed;
        shell.Publisher.PropertyChanged += Changed;
        try
        {
            Click(window.GetNamedControl<Button>(button));
            if (finished()) completion.TrySetResult();
            try { await completion.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true); }
            catch (TimeoutException) { throw new QualificationException("action-timeout:" + button + ":" + shell.Status); }
            await FlushAsync().ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            shell.PropertyChanged -= Changed;
            shell.Publisher.PropertyChanged -= Changed;
        }
    }

    private static void Review(MainWindow window, DesktopShellViewModel shell, bool import = false)
    {
        shell.Navigation.Layout.ReviewCommand.Execute(null);
        window.UpdateLayout();
        if (import)
        {
            window.GetNamedControl<Expander>("OptionalImport").IsExpanded = true;
            window.UpdateLayout();
        }
    }

    private static void Select(MainWindow window, DesktopShellViewModel shell, string id)
    {
        Review(window, shell);
        foreach (string selected in shell.Publisher.SelectedArtifactIds.Where(selected => selected != id).ToArray())
            Include(window, selected, selected: false);
        Include(window, id, selected: true);
    }

    private static void SelectChoice(MainWindow window, DesktopShellViewModel shell, string fieldId, string value)
    {
        JsonElement choices = shell.Workspace.Form!.GetFieldEditor(fieldId).Schema.Keywords.GetProperty("enum");
        int index = choices.EnumerateArray().Select((choice, position) => (choice, position))
            .Single(item => item.choice.ValueKind == JsonValueKind.String && item.choice.GetString() == value).position;
        FieldViewModel field = shell.Workspace.Fields.Single(field => field.Id == fieldId);
        field.RequestFocus();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Input<ComboBox>(window, field).SelectedIndex = index + 1;
    }

    private static Control CommandButton(Control owner, System.Windows.Input.ICommand command)
    {
        Button? button = owner.GetLogicalDescendants().OfType<Button>().SingleOrDefault(button => ReferenceEquals(objA: button.Command, objB: command));
        if (button is not null)
        {
            if (owner is MainWindow fieldWindow && fieldWindow.DataContext is DesktopShellViewModel fieldShell &&
                button.DataContext is FieldViewModel)
            {
                fieldShell.Navigation.Layout.ConfigureCommand.Execute(null);
                fieldWindow.UpdateLayout();
            }
            return button;
        }
        MenuItem header = owner.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
            item.Items.OfType<MenuItem>().Any(action => ReferenceEquals(objA: action.Command, objB: command)));
        if (owner is MainWindow window && window.DataContext is DesktopShellViewModel shell &&
            header.DataContext is FieldViewModel)
        {
            shell.Navigation.Layout.ConfigureCommand.Execute(null);
            window.UpdateLayout();
        }
        header.IsSubMenuOpen = true;
        Dispatcher.UIThread.RunJobs();
        return header.Items.OfType<MenuItem>().Single(item => ReferenceEquals(objA: item.Command, objB: command));
    }

    private static void Include(MainWindow window, string id, bool selected)
    {
        Review(window, (DesktopShellViewModel)window.DataContext!);
        CheckBox control = window.GetLogicalDescendants().OfType<CheckBox>()
            .Single(control => control.DataContext is ArtifactSelectionViewModel artifact && artifact.Id == id);
        control.IsChecked = selected;
        control.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
    }

    private static async Task VerifyJsonAsync(string path, string expected)
    {
        using var actual = JsonDocument.Parse(await File.ReadAllBytesAsync(path).ConfigureAwait(continueOnCapturedContext: true));
        using var specification = JsonDocument.Parse(expected);
        Require(JsonElement.DeepEquals(element1: actual.RootElement, element2: specification.RootElement), "output-bytes");
    }

    private static void RequireSafe(string? value, string privatePath) => Require(value is null ||
        (!value.Contains(privatePath, StringComparison.Ordinal) && !value.Contains("Synthetic private owner", StringComparison.Ordinal)), "sensitive-feedback");
    private static StackPanel Editor(MainWindow window, string title) =>
        window.GetLogicalDescendants().OfType<StackPanel>()
            .First(item => item.DataContext is FieldViewModel model && model.Title == title);
    private static bool IsEditorVisible(MainWindow window, string title) =>
        window.GetLogicalDescendants().OfType<StackPanel>().Any(item =>
            item.DataContext is FieldViewModel model && model.Title == title && item.IsEffectivelyVisible);
    /// <summary>Reveals the editor at an exact configuration pointer, including members of nested groups.</summary>
    private static StackPanel RevealField(MainWindow window, string pointer)
    {
        var shell = (DesktopShellViewModel)window.DataContext!;
        FieldViewModel field = Editors(shell).Single(item => item.EditorPath.ToPointer() == pointer);
        field.RequestFocus();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window.GetLogicalDescendants().OfType<StackPanel>()
            .First(item => ReferenceEquals(objA: item.DataContext, objB: field));
    }

    /// <summary>Every workspace-owned field editor, nested members included; the workspace keeps ownership.</summary>
    private static List<FieldViewModel> Editors(DesktopShellViewModel shell)
    {
        var editors = new List<FieldViewModel>();
        var pending = new Stack<FieldViewModel>(shell.Workspace.Fields);
        while (pending.TryPop(out FieldViewModel? field))
        {
            if (field is not RootFieldViewModel) editors.Add(field);
            foreach (FieldViewModel child in field.Descendants) pending.Push(child);
        }
        return editors;
    }
    private static T Input<T>(MainWindow window, string title) where T : Control
    {
        ((DesktopShellViewModel)window.DataContext!).Navigation.Layout.ConfigureCommand.Execute(null);
        window.UpdateLayout();
        return Named<T>(window, title);
    }
    private static T Input<T>(Control owner, FieldViewModel field) where T : Control
    {
        T[] controls = owner.GetLogicalDescendants().OfType<T>()
            .Where(control => ReferenceEquals(objA: control.DataContext, objB: field) &&
                AutomationProperties.GetName(control) == field.Name).ToArray();
        Require(controls.Length == 1, (controls.Length == 0 ? "field-input-missing:" : "field-input-ambiguous:") + _currentStep);
        return controls[0];
    }
    private static void SetBoolean(Control owner, BooleanFieldViewModel field, bool value)
    {
        Control[] inputs = owner.GetLogicalDescendants().OfType<Control>().Where(control =>
            control is ComboBox or TextBox && ReferenceEquals(objA: control.DataContext, objB: field) &&
            AutomationProperties.GetName(control) == field.Name && control.IsEffectivelyVisible).ToArray();
        Require(inputs.Length == 1, inputs.Length == 0 ? "boolean-editor-missing" : "boolean-editor-ambiguous");
        if (inputs[0] is ComboBox choice) choice.SelectedIndex = value ? 1 : 2;
        else
        {
            var masked = (TextBox)inputs[0];
            Require(masked.PasswordChar != '\0' && field.RequiresMasking,
                "protected-boolean-unmasked");
            masked.Text = value ? "true" : "false";
        }
    }
    private static T Named<T>(Control owner, string name) where T : Control => owner.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);
    private static void Click(Control control)
    {
        Require(control.IsEffectivelyEnabled, "action-unavailable");
        if (control is MenuItem item)
        {
            Require(item.Command?.CanExecute(item.CommandParameter) == true, "action-disabled");
            item.Focus();
            item.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            return;
        }
        var button = (Button)control;
        var command = button.Command ?? throw new QualificationException("action-unbound");
        Require(command.CanExecute(button.CommandParameter), "action-disabled");
        button.Focus();
        command.Execute(button.CommandParameter);
    }
    private static async Task FlushAsync() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
}
