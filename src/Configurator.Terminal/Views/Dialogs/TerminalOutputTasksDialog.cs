namespace Configurator.Terminal.Views.Dialogs;

using System.Text;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Resources;
using Configurator.Terminal.Views.Controls;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal sealed class TerminalOutputTasksDialog : Dialog
{
    private const int TasksPerPage = 8;
    private readonly List<Button> _taskButtons = [];
    private Button PreviousPage { get; }
    private Button NextPage { get; }
    private int _page;
    internal TerminalOutputTasksDialog(DefinitionFormModel form,
        global::Terminal.Gui.App.IApplication? application = null)
    {
        Title = TerminalStrings.Get(key: "OutputTasks", locale: form.Locale);
        Width = Dim.Percent(90);
        var options = form.Definition.Presentation!.OutputSelector!.Options;
        Height = Math.Min(val1: TasksPerPage, val2: options.Count) + (options.Count > TasksPerPage ? 6 : 5);
        AddTasks(form, application);
        PreviousPage = AddPageControl(TasksPerPage, key: "PreviousTaskPage", locale: form.Locale, -1);
        NextPage = AddPageControl(TasksPerPage + 1, key: "NextTaskPage", locale: form.Locale, 1);
        int cancelRow = Math.Min(val1: TasksPerPage, val2: options.Count) + (options.Count > TasksPerPage ? 2 : 0);
        this.AddAction(cancelRow, PresentationStrings.Get(key: "TransferCancel", locale: form.Locale), () =>
        {
            TargetOption = null;
            application?.RequestStop(this);
        }, Dim.Fill());
        ShowPage();
    }

    private void AddTasks(DefinitionFormModel form, global::Terminal.Gui.App.IApplication? application)
    {
        int index = 0;
        foreach (var option in form.Definition.Presentation!.OutputSelector!.Options)
        {
            string position = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var state = form.OutputWorkflow.Tasks.Single(task => task.Option == option.Value);
            string text = form.LocalizedText(DefinitionPath.FromSegments(
                ["presentation", "outputSelector", "options", position, "title"]), option.Title)!
                + " | " + PresentationStrings.OutputStatus(state, form.Locale);
            var button = new Button
            {
                X = 0,
                Y = index++,
                Width = Dim.Fill(),
                Height = 1,
                ShadowStyle = null,
                Text = new string(text.Select(character => char.IsControl(character) ? ' ' : character).ToArray()),
                HotKeySpecifier = (Rune)0xffff
            };
            _taskButtons.Add(button);
            button.Accepting += (_, args) =>
            {
                args.Handled = true;
                TargetOption = option.Value;
                application?.RequestStop(this);
            };
            Add(button);
        }
    }

    private Button AddPageControl(int row, string key, string locale, int delta)
    {
        var button = this.AddChild(new Button
        {
            X = 0,
            Y = row,
            Width = Dim.Fill(),
            Height = 1,
            ShadowStyle = null,
            Text = TerminalStrings.Get(key: key, locale: locale),
            Visible = _taskButtons.Count > TasksPerPage
        });
        button.Accepting += (_, args) => { args.Handled = true; MovePage(delta); };
        return button;
    }

    internal string? TargetOption { get; private set; }

    private void MovePage(int delta)
    {
        _page = Math.Clamp(value: _page + delta, min: 0, max: (_taskButtons.Count - 1) / TasksPerPage);
        ShowPage();
        _taskButtons[_page * TasksPerPage].SetFocus();
    }

    private void ShowPage()
    {
        int first = _page * TasksPerPage;
        for (int index = 0; index < _taskButtons.Count; index++)
        {
            _taskButtons[index].Visible = index >= first && index < first + TasksPerPage;
            if (_taskButtons[index].Visible) _taskButtons[index].Y = index - first;
        }
        PreviousPage.Enabled = _page > 0;
        NextPage.Enabled = first + TasksPerPage < _taskButtons.Count;
    }
}
