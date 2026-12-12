namespace Configurator.Terminal.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalOutputGuidanceTests
{
    [Test]
    [NotInParallel]
    [Arguments("en", 80)]
    [Arguments("ar", 80)]
    [Arguments("en", 120)]
    [Arguments("ar", 120)]
    public async Task AllSixtyFourTasksStayVisibleWithinPagesAndLastTaskCanBeChosen(string locale, int columns)
    {
        using var form = TaskChooserForm(locale, 64);
        await Assert.That(form.OutputWorkflow.Tasks.Count).IsEqualTo(64);
        using var application = Application.Create();
        application.Init("dotnet");
        using var dialog = new TerminalOutputTasksDialog(form, application);
        foreach (string key in new[] { "PreviousTaskPage", "NextTaskPage" })
        {
            await Assert.That(TerminalStrings.Get(key: key, locale: locale)).IsNotEqualTo(key);
            await Assert.That(TerminalStrings.Get(key: key, locale: "ar")).IsNotEqualTo(TerminalStrings.Get(key: key, locale: "en"));
        }
        dialog.BeginInit();
        dialog.EndInit();
        dialog.Layout(new System.Drawing.Size(width: columns, height: columns == 80 ? 24 : 40));
        var reached = new HashSet<string>(StringComparer.Ordinal);
        for (int page = 0; page < 64; page++)
        {
            Button[] visible = dialog.SubViews.OfType<Button>().Where(button => button.Visible).ToArray();
            await Assert.That(visible.All(button => button.Frame.Left >= 0 && button.Frame.Top >= 0
                && button.Frame.Right <= dialog.Viewport.Width && button.Frame.Bottom <= dialog.Viewport.Height)).IsTrue();
            await Assert.That(visible.SelectMany((button, index) => visible.Skip(index + 1)
                .Select(other => System.Drawing.Rectangle.Intersect(a: button.Frame, b: other.Frame)))
                .All(overlap => overlap.Width == 0 || overlap.Height == 0)).IsTrue();
            Button[] tasks = visible.Where(button => button.Text.StartsWith("Task ", StringComparison.Ordinal)).ToArray();
            foreach (Button task in tasks) reached.Add(task.Text.Split(" | ", StringSplitOptions.None)[0]);
            Button? last = tasks.SingleOrDefault(button => button.Text.StartsWith("Task 63 | ", StringComparison.Ordinal));
            if (last is not null)
            {
                Button previous = visible.Single(button => button.Text == TerminalStrings.Get(key: "PreviousTaskPage", locale: locale));
                await Assert.That(previous.Enabled).IsTrue();
                previous.SetFocus();
                previous.InvokeCommand(Command.Accept);
                dialog.Layout(dialog.Frame.Size);
                await Assert.That(last.Visible).IsFalse();
                Button forward = dialog.SubViews.OfType<Button>()
                    .Single(button => button.Text == TerminalStrings.Get(key: "NextTaskPage", locale: locale));
                forward.SetFocus();
                forward.InvokeCommand(Command.Accept);
                dialog.Layout(dialog.Frame.Size);
                await Assert.That(last.Visible).IsTrue();
                await Assert.That(forward.Enabled).IsFalse();
                last.SetFocus();
                last.InvokeCommand(Command.Accept);
                break;
            }
            Button next = visible.Single(button => button.Text == TerminalStrings.Get(key: "NextTaskPage", locale: locale));
            await Assert.That(next.Enabled).IsTrue();
            next.SetFocus();
            next.InvokeCommand(Command.Accept);
            dialog.Layout(dialog.Frame.Size);
        }
        await Assert.That(reached.Count).IsEqualTo(64);
        await Assert.That(dialog.TargetOption).IsEqualTo("task63");
        await Assert.That(form.Validate().TryGetEffectiveValue(
            Configurator.Core.Definitions.DefinitionPath.Parse("/task"), out var selected)).IsTrue();
        await Assert.That(selected.GetString()).IsEqualTo("task00");
    }

    [Test]
    [NotInParallel]
    [Arguments("en", 80)]
    [Arguments("ar", 80)]
    [Arguments("en", 120)]
    [Arguments("ar", 120)]
    public async Task FiveTaskConstructorLayoutKeepsLastTaskAndCancelSeparate(string locale, int columns)
    {
        using var form = TaskChooserForm(locale, 5);
        using var application = Application.Create();
        application.Init("dotnet");
        using var dialog = new TerminalOutputTasksDialog(form, application);
        dialog.BeginInit();
        dialog.EndInit();
        dialog.Layout(new System.Drawing.Size(width: columns, height: columns == 80 ? 24 : 40));
        Button[] visible = dialog.SubViews.OfType<Button>().Where(button => button.Visible).ToArray();
        await Assert.That(visible.Count(button => button.Text.StartsWith("Task ", StringComparison.Ordinal))).IsEqualTo(5);
        await Assert.That(visible.All(button => button.Frame.Left >= 0 && button.Frame.Top >= 0
            && button.Frame.Right <= dialog.Viewport.Width && button.Frame.Bottom <= dialog.Viewport.Height)).IsTrue();
        await Assert.That(visible.SelectMany((button, index) => visible.Skip(index + 1)
            .Select(other => System.Drawing.Rectangle.Intersect(a: button.Frame, b: other.Frame)))
            .All(overlap => overlap.Width == 0 || overlap.Height == 0)).IsTrue();
        Button last = visible.Single(button => button.Text.StartsWith("Task 4 | ", StringComparison.Ordinal));
        last.SetFocus();
        last.InvokeCommand(Command.Accept);
        await Assert.That(dialog.TargetOption).IsEqualTo("task04");
        Button cancel = visible.Single(button => button.Text == PresentationStrings.Get(key: "TransferCancel", locale: locale));
        cancel.SetFocus();
        cancel.InvokeCommand(Command.Accept);
        await Assert.That(dialog.TargetOption).IsNull();
    }

    private static DefinitionFormModel TaskChooserForm(string locale, int count)
    {
        var original = Packed();
        var runtime = JsonNode.Parse(original.CanonicalBytes.Span)!.AsObject();
        runtime["locales"] = new JsonArray("ar", "en");
        runtime["localization"] = JsonNode.Parse("""
            {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
            """);
        var options = new JsonArray();
        var artifacts = new JsonArray();
        var values = new JsonArray();
        JsonNode template = runtime["artifacts"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == "settings")!;
        for (int index = 0; index < count; index++)
        {
            string value = "task" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            values.Add(value);
            var option = new JsonObject
            {
                ["value"] = value,
                ["title"] = "Task " + index,
                ["artifactIds"] = new JsonArray(value)
            };
            if (index == 0)
                option["nextActions"] = new JsonArray(new JsonObject
                {
                    ["targetOption"] = "task" + (count - 1).ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                    ["title"] = "Last task",
                    ["priority"] = "optional"
                });
            options.Add(option);
            JsonNode artifact = template.DeepClone();
            artifact["id"] = value;
            artifact["fileName"] = value + ".json";
            artifact["projection"]!["when"]!["value"] = value;
            artifacts.Add(artifact);
        }
        runtime["configuration"]!["properties"]!["task"]!["enum"] = values;
        runtime["configuration"]!["properties"]!["task"]!["x-configurator"]!["initialValue"] = "task00";
        runtime["presentation"]!["outputSelector"]!["options"] = options;
        runtime["artifacts"] = artifacts;
        var form = new DefinitionFormModel(Configurator.Core.Definitions.DefinitionCodec.ParseJson(
            Encoding.UTF8.GetBytes(runtime.ToJsonString())).Preparation);
        form.SelectLocale(locale);
        return form;
    }
}
