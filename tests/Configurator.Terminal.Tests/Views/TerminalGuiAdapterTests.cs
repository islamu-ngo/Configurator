namespace Configurator.Terminal.Tests;

using System.Drawing;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.App;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalGuiAdapterTests
{
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
    [Test]
    [NotInParallel]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiagnosticNaturalStatusDrawCompletesWithoutDependingOnDeferredSentinel(bool coalescing)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var harness = new Harness(initialize: true, beforePreparation: token => release.Task.WaitAsync(token));
        var window = harness.Window;
        IApplication application = window.ProbeApplication;
        object watchdog = application.AddTimeout(TimeSpan.FromSeconds(12), () =>
        {
            application.RequestStop(window);
            return false;
        }) ?? throw new InvalidOperationException("diagnostic-owner-loop-required");
        Task<bool> proof = ObserveAndStopAsync();
        try
        {
            application.Run(window);
            await Assert.That(await proof.WaitAsync(TimeSpan.FromSeconds(1))
                .ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        }
        finally
        {
            release.TrySetResult();
            application.RemoveTimeout(watchdog);
            // The one-second assertion only bounds the wait. The observer has its own bounded
            // dispatch and feedback waits and must detach from the window before disposal.
            if (!proof.IsCompleted) await proof.ConfigureAwait(continueOnCapturedContext: true);
        }

        async Task<bool> ObserveAndStopAsync()
        {
            try
            {
                return await Configurator.Engineering.MeasureNativePreparation.VerifyTerminalFeedbackOrderingAsync(window, () =>
                {
                    if (coalescing) window.Prepare();
                    window.Validate();
                }, coalescing).ConfigureAwait(continueOnCapturedContext: false);
            }
            finally
            {
                application.AddTimeout(TimeSpan.Zero, () =>
                {
                    application.RequestStop(window);
                    return false;
                });
            }
        }
    }
#endif

    [Test]
    [NotInParallel]
    public async Task PreparationFaultDoesNotAskForAnswerCorrections()
    {
        using var harness = new Harness(manualDispatch: true,
            beforePreparation: _ => throw new InvalidOperationException("synthetic-fault"));
        harness.Window.Prepare();
        await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        harness.DrainCallbacks();
        await Assert.That(harness.Window.StatusText).IsEqualTo(TerminalStrings.Get("PreparationFailed"));
        await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-fault");
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task EarlyScopeActionChangesOneRevisionAndRestrictsDestinationNavigation()
    {
        using var form = new DefinitionFormModel(DeploymentDefinition().Preparation);
        form.SetValue(["dashboardName"], System.Text.Json.JsonSerializer.SerializeToElement("dashboard"));
        using var harness = new Harness(initialize: true, manualDispatch: true,
            form: form);
        Button scope = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text.Contains("Dashboard only", StringComparison.Ordinal));
        long revision = harness.Form.InputRevision;
        await Assert.That(scope.SetFocus()).IsTrue();
        scope.InvokeCommand(Command.Accept);
        harness.DrainCallbacks();
        await Assert.That(harness.Form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(harness.Form.Snapshot().Values["scope"].GetString()).IsEqualTo("dashboard");
        await Assert.That(harness.Form.Validate().IsReady).IsTrue();
        await Assert.That(harness.Operation.ArtifactId).IsEqualTo("dashboard");
        await Assert.That(harness.Operation.SelectedArtifactIds.SequenceEqual(["dashboard"])).IsTrue();
        Button artifact = harness.Window.SubViews.OfType<Button>()
            .Single(button => button.Text == TerminalStrings.Get("Artifact"));
        artifact.InvokeCommand(Command.Accept);
        await Assert.That(harness.Operation.ArtifactId).IsEqualTo("dashboard");
        await Assert.That(() => harness.Operation.ArtifactId = "worker").Throws<InvalidOperationException>();
        await Assert.That(harness.Window.SubViews.OfType<Label>().Any(label =>
            label.Text.Contains("Worker password", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task ScopeChangeRejectsHeldPreparationAndPreservesInactiveAnswers()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var form = new DefinitionFormModel(DeploymentDefinition().Preparation);
        form.SetValue(["workerPassword"], System.Text.Json.JsonSerializer.SerializeToElement("synthetic-worker-sentinel"));
        form.SetValue(["dashboardName"], System.Text.Json.JsonSerializer.SerializeToElement("dashboard"));
        using var harness = new Harness(manualDispatch: true, form: form, beforePreparation: async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
        });
        harness.Operation.ArtifactId = "worker";
        harness.Operation.ToggleCurrentArtifact();
        harness.Window.Prepare();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text.Contains("Dashboard only", StringComparison.Ordinal))
                .InvokeCommand(Command.Accept);
            harness.DrainCallbacks();
        }
        finally { release.TrySetResult(); }
        await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        harness.DrainCallbacks();
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
        await Assert.That(form.Snapshot().Values["workerPassword"].GetString()).IsEqualTo("synthetic-worker-sentinel");
        await Assert.That(harness.Window.StatusText).DoesNotContain("synthetic-worker-sentinel");
        await Assert.That(harness.Operation.SelectedArtifactIds.SequenceEqual(["dashboard"])).IsTrue();
    }

    private static Definition DeploymentDefinition()
    {
        var source = EditingSource(properties: """
            "recipe":{"title":"Recipe","type":"string","enum":["split"],"x-configurator":{"sensitivity":"public","initialValue":"split"}},
            "scope":{"title":"Scope","type":"string","enum":["all","dashboard"],"x-configurator":{"sensitivity":"public","initialValue":"all"}},
            "workerPassword":{"title":"Worker password","type":"string","x-configurator":{"sensitivity":"secret"}},
            "dashboardName":{"title":"Dashboard name","type":"string","x-configurator":{"sensitivity":"public"}}
            """, @required: """["recipe","scope","workerPassword","dashboardName"]""");
        source["deployment"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"recipePointer":"/recipe","scopePointer":"/scope",
             "components":[{"id":"worker","title":"Worker"},{"id":"dashboard","title":"Dashboard"}],
             "recipes":[{"id":"split","title":"Separate processes","scopes":[
               {"id":"all","title":"All components","componentIds":["worker","dashboard"],"artifactIds":["worker","dashboard"]},
               {"id":"dashboard","title":"Dashboard only","componentIds":["dashboard"],"artifactIds":["dashboard"],"primaryArtifactId":"dashboard"}]}]}
            """);
        source["outputs"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"worker.json":{"id":"worker","format":"json","targetUpdateMode":"create","restartRequirement":"process",
              "consumerIds":["worker"],"bindings":{"/password":{"scope":"root","path":"/workerPassword"}}},
             "dashboard.json":{"id":"dashboard","format":"json","targetUpdateMode":"create","restartRequirement":"process",
              "consumerIds":["dashboard"],"bindings":{"/name":{"scope":"root","path":"/dashboardName"}}}}
            """);
        return DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    [Test]
    [NotInParallel]
    public async Task ScopedNativeSaveCreatesOnlyItsDeclaredRecipientFile()
    {
        if (!OperatingSystem.IsLinux()) return;
        string directory = Directory.CreateTempSubdirectory("configurator-scoped-terminal-").FullName;
        try
        {
            using var form = new DefinitionFormModel(DeploymentDefinition().Preparation);
            form.SetValue(["workerPassword"], System.Text.Json.JsonSerializer.SerializeToElement("synthetic-worker-sentinel"));
            form.SetValue(["dashboardName"], System.Text.Json.JsonSerializer.SerializeToElement("dashboard"));
            using var harness = new Harness(initialize: true, directory: directory, manualDispatch: true, form: form);
            harness.Window.SubViews.OfType<Button>()
                .Single(button => button.Text.Contains("Dashboard only", StringComparison.Ordinal))
                .InvokeCommand(Command.Accept);
            harness.DrainCallbacks();
            harness.Window.Prepare();
            await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            await Assert.That(harness.Operation.IsPrepared).IsTrue();
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            harness.Workspace.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(PresentationWorkspace.IsBusy) && !harness.Workspace.IsBusy)
                    settled.TrySetResult();
            };
            harness.Window.Save();
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(path1: directory, path2: "dashboard.json")).ConfigureAwait(continueOnCapturedContext: true))
                .IsEqualTo("""{"name":"dashboard"}""");
            await Assert.That(File.Exists(Path.Combine(path1: directory, path2: "worker.json"))).IsFalse();
            await Assert.That(File.GetUnixFileMode(Path.Combine(path1: directory, path2: "dashboard.json")))
                .IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static Definition EditingDefinition(string properties, string required = "[]") =>
        DefinitionSourceCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(EditingSource(properties: properties, @required: required).ToJsonString()));

    private static System.Text.Json.Nodes.JsonObject EditingSource(string properties, string required = "[]")
    {
        var source = System.Text.Json.Nodes.JsonNode.Parse($$$$$$"""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"9282a2b1-84a0-436d-8c4d-1c75b81d314c","revision":1},
             "project":{"id":"example","name":"Example","publisher":"example"},"applicationVersions":["1"],"entryPoints":["setup"],
             "configuration":{"type":"object","additionalProperties":false,"required":{{{{{{required}}}}}},
               "x-configurator":{"sensitivity":"public"},"properties":{ {{{{{{properties}}}}}} }},
             "outputs":{"config.json":{"id":"config","format":"json","targetUpdateMode":"create","restartRequirement":"process",
               "projection":{"op":"object","members":{}}}}}
            """)!.AsObject();
        var pointers = new System.Text.Json.Nodes.JsonArray();
        foreach (string name in source["configuration"]!["properties"]!.AsObject().Select(property => property.Key))
            pointers.Add(DefinitionPath.FromSegments([name]).ToPointer());
        source["presentation"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"defaultJourney":"guided","navigation":"sections",
             "sections":[{"id":"settings","title":"Settings","pointers":[]}],
             "journeys":[{"id":"guided","title":"Guided","sections":["settings"]}]}
            """);
        source["presentation"]!["sections"]![0]!["pointers"] = pointers;
        return source;
    }

    [Test]
    [Arguments("edit")]
    [Arguments("clear")]
    [Arguments("selection")]
    [Arguments("dispose")]
    public async Task SuspendedPreparationKeepsOwnerResponsiveAndRejectsRetiredReadiness(string transition)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var harness = new Harness(manualDispatch: true, beforePreparation: async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(continueOnCapturedContext: true);
        });
        harness.Window.Prepare();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(harness.Window.PreparationCompletion.IsCompleted).IsFalse();
        try
        {
            switch (transition)
            {
                case "edit": harness.Window.PublicInput.Text = "new-public-value"; break;
                case "clear": harness.Window.ClearPrivateState(); break;
                case "selection": harness.Operation.ToggleCurrentArtifact(); break;
                case "dispose": harness.Operation.Dispose(); break;
            }
        }
        finally { release.TrySetResult(); }
        await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        harness.DrainCallbacks();
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
        await Assert.That(harness.Window.StatusText).DoesNotContain("privateValue");
    }

    [Test]
    public async Task EditingAfterPreparationStartsCannotRestoreReadiness()
    {
        using var harness = new Harness(manualDispatch: true);
        harness.Window.Prepare();
        harness.Form.GetFieldEditor("name").Input.Text = "changed-after-start";
        await harness.Window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        harness.DrainCallbacks();
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
        await Assert.That(harness.Form.Snapshot().Values["name"].GetString()).IsEqualTo("changed-after-start");
    }

    [Test]
    public async Task UncommittedFieldEditsInvalidatePreparedArtifactImmediately()
    {
        using var harness = new Harness();
        await Assert.That(harness.Operation.AdoptPreparation(await harness.Operation.PrepareAsync().ConfigureAwait(continueOnCapturedContext: true))).IsEqualTo(TerminalPreparationCode.Ready);
        harness.Window.PublicInput.Text = "changed but not applied";
        await Assert.That(harness.Operation.IsPrepared).IsFalse();
        await Assert.That(harness.Workspace.Output).IsEmpty();
    }

    private sealed class Harness : IDisposable
    {
        private readonly IApplication _application;
        private readonly PresentationSession _session;
        private readonly System.Threading.Channels.Channel<Action> _dispatch = System.Threading.Channels.Channel.CreateUnbounded<Action>();
        internal Harness(bool initialize = false, bool empty = false, string? directory = null,
            Func<CancellationToken, Task>? beforePublication = null, DefinitionFormModel? form = null,
            bool manualDispatch = false, Func<CancellationToken, Task>? beforePreparation = null)
        {
            _application = Application.Create();
            if (initialize) _application.Init("dotnet");
            Form = form ?? (empty ? new DefinitionFormModel(TerminalDefinitionFixture.Definition().Preparation) : TerminalDefinitionFixture.Form());
            Secret = new TerminalSecretBuffer(262144, urlSafeOnly: false);
            Operation = new TerminalArtifactOperation(Form, new ProtectedArtifactWriter(), directory ?? Path.GetTempPath(), beforePublication,
                beforePreparation: beforePreparation);
            _session = new PresentationSession(new StrongReferenceMessenger());
            WorkspaceId.TryCreate("definition", out var id);
            Workspace = _session.CreateWorkspace(id, Operation);
            Workspace.Activate();
            Window = new TerminalWindow(_application, Workspace, Operation, Secret,
                dispatch: manualDispatch ? callback => _dispatch.Writer.TryWrite(callback) : null,
                cooperativeYield: _ => ValueTask.CompletedTask);
            Window.Frame = new Rectangle(x: 0, y: 0, width: 100, height: 30);
            Window.ApplyViewportPolicy(Window.Frame.Size);
        }
        internal DefinitionFormModel Form { get; }
        internal TerminalSecretBuffer Secret { get; }
        internal TerminalArtifactOperation Operation { get; }
        internal PresentationWorkspace Workspace { get; }
        internal TerminalWindow Window { get; }
        internal void DrainCallbacks()
        {
            while (_dispatch.Reader.TryRead(out Action? callback)) callback();
        }
        internal async Task ChangeView(Action change)
        {
            DrainCallbacks();
            Task<Action> dispatched = _dispatch.Reader.ReadAsync().AsTask();
            change();
            (await dispatched.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true))();
            DrainCallbacks();
        }
        internal async Task CompleteImport()
        {
            while (Window.IsImportBusy)
            {
                Action callback = await _dispatch.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                callback();
            }
            await Window.ImportCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            while (_dispatch.Reader.TryRead(out Action? callback)) callback();
        }
        internal async Task PumpUntil(Task completed)
        {
            while (!completed.IsCompleted)
            {
                Action callback = await _dispatch.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
                callback();
            }
            await completed.ConfigureAwait(continueOnCapturedContext: true);
        }
        public void Dispose()
        {
            Window.Dispose();
            Workspace.Dispose();
            Operation.Dispose();
            Secret.Dispose();
            Form.Dispose();
            _session.Dispose();
            _application.Dispose();
        }
    }
}
