namespace Configurator.Desktop.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Configurator.Artifacts;
using Configurator.Desktop.Composition;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Windows;

internal sealed partial class DesktopApplicationTests
{
    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task DeploymentPickerAcceptsOneCompatiblePairAndRemovesOrdinarySelectorEditors(string locale)
    {
        var result = await InWindowAsync(async window =>
        {
            var shell = (DesktopShellViewModel)window.DataContext!;
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopDeploymentContextTests.Definition().CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);
            shell.Workspace.SelectedLocale = locale;
            window.UpdateLayout();
            var selector = window.GetNamedControl<ComboBox>("ConfigurationContext");
            long revision = shell.Workspace.Form!.InputRevision;
            selector.SelectedItem = shell.Workspace.ConfigurationChoices.Single(choice => choice.ScopeId == "dashboard");
            Dispatcher.UIThread.RunJobs();
            bool focused = selector.Focus();
            return (revision: shell.Workspace.Form.InputRevision - revision,
                scope: shell.Workspace.Form.ConfigurationContext?.ScopeId,
                selected: shell.Workspace.SelectedConfigurationContext?.ScopeId,
                focused, named: !string.IsNullOrWhiteSpace(AutomationProperties.GetName(selector)),
                duplicateSelectors: shell.Workspace.Fields.Any(field => field.IsVisible && (field.Id is "recipe" or "scope")));
        }).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(result.revision).IsEqualTo(1);
        await Assert.That(result.scope).IsEqualTo("dashboard");
        await Assert.That(result.selected).IsEqualTo("dashboard");
        await Assert.That(result.focused).IsTrue();
        await Assert.That(result.named).IsTrue();
        await Assert.That(result.duplicateSelectors).IsFalse();
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true, OverlayPopups = false });

    private static DesktopShellViewModel Shell(
        Func<string, ReadOnlyMemory<byte>, CancellationToken, Task<ProtectedArtifactCommitResult>>? save = null) =>
        DesktopTestContext.Root(save ?? ((_, _, _) => Task.FromResult(ProtectedArtifactCommitResult.InstalledVerified())),
            Path.GetTempPath(), protectedOutputAvailable: true);

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("configurator-desktop-bundle-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static bool RenderedField(MainWindow window, string title) =>
        window.GetLogicalDescendants().OfType<StackPanel>().Any(control =>
            control.DataContext is FieldViewModel field && field.Title == title && control.IsEffectivelyVisible);

    private static T Input<T>(MainWindow window, string title) where T : Control
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window.GetLogicalDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == title);
    }
    private static void EnterReview(MainWindow window, bool import = false)
    {
        window.GetNamedControl<SukiUI.Controls.SukiSideMenu>("StageRail").SelectedItem =
                    window.GetNamedControl<SukiUI.Controls.SukiSideMenuItem>("ReviewStage");
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        if (import)
        {
            window.GetNamedControl<Expander>("OptionalImport").IsExpanded = true;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }
    private static void ClickFieldAction(MainWindow window, System.Windows.Input.ICommand command)
    {
        MenuItem header = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
            item.Items.OfType<MenuItem>().Any(action => ReferenceEquals(objA: action.Command, objB: command)));
        header.IsSubMenuOpen = true;
        Dispatcher.UIThread.RunJobs();
        MenuItem action = header.Items.OfType<MenuItem>().Single(item => ReferenceEquals(objA: item.Command, objB: command));
        if (!action.IsEffectivelyEnabled || !command.CanExecute(action.CommandParameter))
            throw new InvalidOperationException("field-action-disabled");
        action.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Button button)
    {
        var command = button.Command ?? throw new InvalidOperationException("action-unbound");
        if (button.IsEffectivelyEnabled && command.CanExecute(button.CommandParameter))
        {
            button.Focus();
            command.Execute(button.CommandParameter);
        }
    }

    private static Task<T> InWindow<T>(Func<MainWindow, T> action) =>
        InWindowAsync(window => Task.FromResult(action(window)));

    private static Task CompletePreparationAsync(DesktopShellViewModel shell) =>
        (shell.Publisher.PrepareSelectionCommand.ExecutionTask ?? throw new InvalidOperationException("prepare-command-not-started"))
            .WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task<T> InWindowAsync<T>(Func<MainWindow, Task<T>> action)
    {
        return await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = Shell();
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
            var window = new MainWindow { DataContext = shell };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return await action(window).ConfigureAwait(continueOnCapturedContext: true);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: false);
    }

    [Test]
    [NotInParallel]
    public async Task RealCloseControlsRemainReachableAndForceCloseFencesLateResults()
    {
        var observed = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var clock = new DesktopCloseLifecycleTests.CloseClock();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ReadOnlyMemory<byte> borrowed = default;
            using var shell = DesktopTestContext.Root(async (_, bytes, _) =>
            {
                borrowed = bytes;
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
                return ProtectedArtifactCommitResult.InstalledUnverified().WithCleanupFailure();
            }, protectedOutputAvailable: true, timeProvider: clock);
            var window = new MainWindow { DataContext = shell, Width = 600, Height = 540 };
            int closeCount = 0;
            window.Closed += (_, _) => { closeCount++; closed.TrySetResult(); };
            try
            {
                window.Show();
                await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(Definition()).ConfigureAwait(continueOnCapturedContext: true);
                shell.Publisher.ArtifactId = "environment";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                await shell.Publisher.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true);
                Task saving = shell.Publisher.SaveAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                using var decision = new DesktopCloseLifecycleTests.CloseDecisionSignal(shell);
                window.Close();
                clock.Advance(TimeSpan.FromSeconds(2));
                await decision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window.UpdateLayout();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var stay = window.GetNamedControl<Button>("StayOpen");
                var force = window.GetNamedControl<Button>("ForceClose");
                bool reachable = stay.IsEffectivelyVisible && stay.IsEffectivelyEnabled &&
                    force.IsEffectivelyVisible && force.IsEffectivelyEnabled &&
                    ReferenceEquals(objA: stay.Command, objB: shell.StayOpenCommand) &&
                    ReferenceEquals(objA: force.Command, objB: shell.ForceCloseCommand) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(force)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(stay)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(force)) && stay.Focus() && stay.IsFocused;
                bool heldOpen = window.IsVisible && !closed.Task.IsCompleted && !shell.ActiveCompletion.IsCompleted;
                Click(stay);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                bool stayed = window.IsVisible && !shell.IsClosing && shell.IsBusy;
                using var nextDecision = new DesktopCloseLifecycleTests.CloseDecisionSignal(shell);
                window.Close();
                clock.Advance(TimeSpan.FromSeconds(2));
                await nextDecision.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                Click(force);
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                bool retained = !shell.ActiveCompletion.IsCompleted &&
                    borrowed.Span.SequenceEqual("NAME=Example service\n"u8);
                release.TrySetResult();
                await saving.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                return (reachable, heldOpen, stayed, retained, closeCount,
                    detached: window.DataContext is null && shell.Workspace.Form is null && !window.IsVisible,
                    cleared: borrowed.ToArray().All(value => value == 0),
                    installed: shell.Publisher.PublicationHistory.Single().Outcomes.Single().Result!.InstallationEstablished);
            }
            finally
            {
                release.TrySetResult();
                await shell.ActiveCompletion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: true);
                window.Close();
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(observed.reachable && observed.heldOpen && observed.stayed && observed.retained).IsTrue();
        await Assert.That(observed.closeCount).IsEqualTo(1);
        await Assert.That(observed.detached && observed.cleared && observed.installed).IsTrue();
    }

    internal static byte[] Definition(long revision = 1) => Encoding.UTF8.GetBytes(
        """
        {
          "schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"69cdb122-41d2-4fab-9b82-7929a889c726",
          "revision":REVISION,"project":{"id":"example.service","name":"Example setup","publisher":"example"},
          "applicationVersions":["1.0"],"entryPoints":["setup"],"locales":["en"],
          "requiredCapabilities":["environment.docker-run","predicate.root","projection.copy","projection.list","projection.object",
            "schema.array","schema.boolean","schema.bounds","schema.enum","schema.integer","schema.notBlank",
            "schema.number","schema.object","schema.string","values.initial"],
          "configuration":{"type":"object","additionalProperties":false,"required":["name"],
            "x-configurator":{"sensitivity":"public"},"properties":{
              "name":{"type":"string","title":"Service name",
                "x-configurator":{"initialValue":"Example service","notBlank":true,"sensitivity":"public","detail":"basic"}},
              "mode":{"type":"string","title":"Mode","enum":["local","remote"],"description":"Remote mode needs a declared port.",
                "x-configurator":{"initialValue":"local","sensitivity":"public","detail":"basic"}},
              "enabled":{"type":"boolean","title":"Enabled","x-configurator":{"initialValue":true,"sensitivity":"public","detail":"standard"}},
              "port":{"type":"integer","title":"Port","minimum":1,"maximum":65535,
                "x-configurator":{"initialValue":443,"sensitivity":"public","detail":"standard",
                  "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/mode"},"value":"remote"}}},
              "ratio":{"type":"number","title":"Ratio","x-configurator":{"initialValue":1,"sensitivity":"public","detail":"standard"}},
              "owner":{"type":"object","title":"Owner","additionalProperties":false,
                "x-configurator":{"sensitivity":"public","detail":"standard"},"properties":{
                  "name":{"type":"string","title":"Owner name","x-configurator":{"sensitivity":"sensitive","detail":"standard"}},
                  "age":{"type":"integer","title":"Owner age","x-configurator":{"sensitivity":"public","detail":"standard"}}}},
              "hosts":{"type":"array","items":{"type":"string","x-configurator":{"sensitivity":"public"}},
                "title":"Hosts","maxItems":3,"x-configurator":{"sensitivity":"public","detail":"standard"}},
              "note":{"type":"string","title":"Advanced note","maxLength":8,"x-configurator":{"sensitivity":"public","detail":"advanced"}}
            }},
          "artifacts":[
            {"id":"config","format":"json","fileName":"service.json","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}},
                "owner":{"op":"copy","reference":{"scope":"root","path":"/owner"}},"hosts":{"op":"copy","reference":{"scope":"root","path":"/hosts"}}}}},
            {"id":"environment","format":"dotenv","fileName":"service.env","surface":"process-environment","environmentDialect":"docker-run","targetUpdateMode":"create","restartRequirement":"process",
              "projection":{"op":"object","members":{"NAME":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}},
            {"id":"yaml","format":"yaml","fileName":"service.yaml","targetUpdateMode":"replace","restartRequirement":"none",
              "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}},
            {"id":"notes","format":"markdown","fileName":"notes.md","targetUpdateMode":"generationOnly","restartRequirement":"none",
              "projection":{"op":"list","items":[{"op":"copy","reference":{"scope":"root","path":"/name"}}]}}
          ]
        }
        """.Replace(oldValue: "REVISION", newValue: revision.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

    internal static byte[] DefinitionWithExperiences(bool includeArabic = false, long revision = 2)
    {
        JsonObject source = JsonNode.Parse(Definition(revision))!.AsObject();
        if (includeArabic)
        {
            source["locales"] = new JsonArray("ar", "en");
            source["localization"] = JsonNode.Parse("""
                {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
                """);
        }
        source["presentation"] = JsonNode.Parse("""
            {"defaultJourney":"deployment","navigation":"sections",
             "sections":[{"id":"service","title":"Service settings","pointers":["/name","/mode","/enabled","/port","/ratio","/owner","/hosts","/note"]}],
             "journeys":[
               {"id":"deployment","title":"Prepare deployment","sections":["service"]},
               {"id":"inspection","title":"Inspect all settings","sections":["service"]}]}
            """);
        return Encoding.UTF8.GetBytes(source.ToJsonString());
    }
}
