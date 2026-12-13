namespace Configurator.Desktop.Tests;

using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Desktop.Contracts;
using Configurator.Desktop.Platform.Storage;
using Configurator.Desktop.Platform.Threading;
using Configurator.Desktop.Resources;
using Configurator.Desktop.ViewModels.Editors;
using Configurator.Desktop.ViewModels.Fields;
using Configurator.Desktop.ViewModels.Panels;
using Configurator.Desktop.ViewModels.Shell;
using Configurator.Desktop.Views.Panels;
using Configurator.Desktop.Views.Windows;
using Configurator.Presentation.Store;
using SukiUI.Theme;

internal sealed class DesktopRichWidgetsAndExplorerTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => DesktopApplicationTests.BuildAvaloniaApp();

    [Test]
    [NotInParallel]
    public async Task InlineGuidanceAndRichWidgetsRenderDirectlyInVisualTreeWithoutTooltipHiding()
    {
        byte[] schema = Encoding.UTF8.GetBytes("""
            {
              "$schema": "urn:islamu:configurator:authoring:v0.0.1",
              "identity": { "familyId": "a1b2c3d4-1111-4222-8333-444455556666", "revision": 1 },
              "project": { "id": "rich-desktop", "name": "Rich Desktop Fixture" },
              "applicationVersions": [ "1.0.0" ],
              "configuration": {
                "type": "object",
                "additionalProperties": false,
                "x-configurator": { "sensitivity": "public" },
                "properties": {
                  "hostTimeout": {
                    "type": "integer",
                    "minimum": 100,
                    "maximum": 5000,
                    "deprecated": true,
                    "title": "Host Timeout",
                    "description": "Maximum duration before socket abort",
                    "x-configurator": {
                      "sensitivity": "public",
                      "detail": "basic",
                      "units": "ms",
                      "placeholder": "1000",
                      "defaultText": "1000 ms",
                      "deprecationMessage": "Use gatewayTimeout in v2",
                      "widget": "slider"
                    }
                  },
                  "notes": {
                    "type": "string",
                    "title": "Operator Notes",
                    "x-configurator": { "sensitivity": "public", "detail": "basic", "widget": "multiline", "rows": 4 }
                  },
                  "mode": {
                    "type": "string",
                    "enum": [ "local", "relay" ],
                    "x-configurator": {
                      "sensitivity": "public",
                      "detail": "basic",
                      "widget": "radio",
                      "choices": [
                        { "value": "local", "label": "Local Only", "explanation": "Runs embedded listener only" },
                        { "value": "relay", "label": "Relay Bridge", "explanation": "Connects through upstream relay" }
                      ]
                    }
                  },
                  "strictTls": {
                    "type": "boolean",
                    "title": "Strict TLS",
                    "x-configurator": { "sensitivity": "public", "detail": "basic", "widget": "switch" }
                  },
                  "routes": {
                    "type": "array",
                    "title": "Routes",
                    "x-configurator": {
                      "sensitivity": "public",
                      "detail": "basic",
                      "itemTitlePointer": "/name",
                      "uniqueBy": "/name"
                    },
                    "items": {
                      "type": "object",
                      "additionalProperties": false,
                      "x-configurator": { "sensitivity": "public" },
                      "required": [ "name" ],
                      "properties": {
                        "name": { "type": "string", "minLength": 1, "x-configurator": { "sensitivity": "public", "detail": "basic" } }
                      }
                    }
                  },
                  "apiSecret": {
                    "type": "string",
                    "minLength": 8,
                    "title": "API Secret",
                    "x-configurator": { "sensitivity": "secret", "detail": "basic", "secret": { "kind": "password", "acquisition": "local", "generation": { "length": 24 } } }
                  }
                },
                "required": [ "apiSecret" ]
              },
              "presentation": {
                "defaultJourney": "default",
                "navigation": "sections",
                "sections": [
                  {
                    "id": "main",
                    "title": "Main",
                    "pointers": [ "/hostTimeout", "/notes", "/mode", "/strictTls", "/routes", "/apiSecret" ],
                    "groups": [
                      {
                        "id": "collapsed-secrets",
                        "title": "Collapsed Group",
                        "detail": "basic",
                        "collapsed": true,
                        "pointers": [ "/apiSecret" ]
                      }
                    ]
                  }
                ],
                "journeys": [
                  { "id": "default", "title": "Standard", "detail": "basic", "sections": [ "main" ] }
                ]
              },
              "outputs": { "config.json": { "id": "config", "format": "json" } }
            }
            """);

        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            var clipboard = new RecordingClipboard();
            var messenger = new WeakReferenceMessenger();
            var dialogs = new NoDialogs();
            var loader = DesktopTestContext.Loader(messenger, dialogs);
            var workspace = new FormWorkspaceViewModel(messenger, clipboard);
            var publisher = new ArtifactPublisherViewModel(messenger, dialogs, new ProtectedArtifactWriter());
            var importReview = new DesktopImportReviewViewModel(messenger, dialogs, publisher, DesktopLocalFiles.OpenRead, DesktopDispatcher.YieldDispatcherAsync, DesktopDispatcher.Deliver);
            using var shell = new DesktopShellViewModel(messenger, loader, workspace, publisher, importReview);
            await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DefinitionSourceCodec.ParseJson(schema).CanonicalBytes).ConfigureAwait(continueOnCapturedContext: true);

            var routes = (ListFieldViewModel)shell.Workspace.Fields.Single(f => f.Id == "routes");
            routes.SupplyCommand.Execute(null);
            routes.AddItemCommand.Execute(null);
            routes.AddItemCommand.Execute(null);
            ((ObjectFieldViewModel)routes.Items[0]).Children.Single(f => f.Id == "name").Text = "dup";
            ((ObjectFieldViewModel)routes.Items[1]).Children.Single(f => f.Id == "name").Text = "dup";

            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 900 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var visibleTexts = window.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(tb => tb.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(tb.Text))
                    .Select(tb => tb.Text!)
                    .ToArray();

                var timeoutField = shell.Workspace.Fields.Single(f => f.Id == "hostTimeout");
                var notesField = shell.Workspace.Fields.Single(f => f.Id == "notes");
                var notesBox = window.GetVisualDescendants().OfType<TextBox>()
                    .Single(tb => ReferenceEquals(objA: tb.DataContext, objB: notesField));
                var radioChoices = window.GetVisualDescendants().OfType<RadioButton>()
                    .Where(rb => rb.DataContext is EnumChoice choice && (choice.Label == "Local Only" || choice.Label == "Relay Bridge"))
                    .ToArray();
                var boolField = (BooleanFieldViewModel)shell.Workspace.Fields.Single(f => f.Id == "strictTls");
                var switchControl = window.GetVisualDescendants().OfType<ToggleSwitch>()
                    .Single(ts => ReferenceEquals(objA: ts.DataContext, objB: boolField));
                var sliderControl = window.GetVisualDescendants().OfType<Slider>()
                    .Single(sl => ReferenceEquals(objA: sl.DataContext, objB: timeoutField));
                var timeoutEditor = window.GetVisualDescendants().OfType<TextBox>()
                    .Single(editor => ReferenceEquals(objA: editor.DataContext, objB: timeoutField));

                Button? publicCopyBtn = window.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(btn => ReferenceEquals(objA: btn.DataContext, objB: timeoutField) && btn.Name == "CopyWireKey" && btn.IsVisible);
                var secretField = shell.Workspace.Fields.Single(f => f.Id == "apiSecret");
                var secretEditors = window.GetVisualDescendants().OfType<TextBox>()
                    .Where(editor => ReferenceEquals(objA: editor.DataContext, objB: secretField)).ToArray();
                Button? secretCopyBtn = window.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(btn => ReferenceEquals(objA: btn.DataContext, objB: secretField) && btn.Name == "CopyWireKey" && btn.IsVisible);
                publicCopyBtn?.Command?.Execute(publicCopyBtn.CommandParameter);

                shell.Workspace.Validate();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                bool groupAutoExpanded = shell.Navigation.SelectedSection?.Groups
                    .FirstOrDefault(g => g.Id == "collapsed-secrets")?.IsExpanded == true;

                return (
                    hasUnits: visibleTexts.Any(t => t.Contains("ms", StringComparison.Ordinal)),
                    hasDefault: visibleTexts.Any(t => t.Contains("1000 ms", StringComparison.Ordinal)),
                    hasDeprecation: visibleTexts.Any(t => t.Contains("Use gatewayTimeout in v2", StringComparison.Ordinal)),
                    hasChoiceExplanation: visibleTexts.Any(t => t.Contains("Runs embedded listener only", StringComparison.Ordinal)),
                    multilineAcceptsReturn: notesBox.AcceptsReturn,
                    radioCount: radioChoices.Length,
                    omittedSwitchStartsNull: !boolField.Value.HasValue && switchControl.IsChecked is null,
                    sliderBounds: sliderControl.Minimum == 100d && sliderControl.Maximum == 5000d,
                    unitOnEditor: TextBoxExtensions.GetUnit(timeoutEditor)?.ToString(),
                    secretEditorProtected: secretEditors.Length > 0 &&
                        secretEditors.All(editor => editor.PasswordChar != '\0' &&
                            !TextBoxExtensions.GetAddDeleteButton(editor)),
                    itemTitleRendered: routes.Items[0].Title.Contains("dup", StringComparison.Ordinal),
                    uniqueDuplicateDetected: routes.HasDuplicateKeys,
                    groupAutoExpanded,
                    copiedPublicKey: clipboard.CopiedValues.Contains("hostTimeout"),
                    secretCopySuppressed: secretCopyBtn is null);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.hasUnits).IsTrue();
        await Assert.That(result.hasDefault).IsTrue();
        await Assert.That(result.hasDeprecation).IsTrue();
        await Assert.That(result.hasChoiceExplanation).IsTrue();
        await Assert.That(result.multilineAcceptsReturn).IsTrue();
        await Assert.That(result.radioCount).IsGreaterThanOrEqualTo(2);
        await Assert.That(result.omittedSwitchStartsNull).IsTrue();
        await Assert.That(result.sliderBounds).IsTrue();
        await Assert.That(result.unitOnEditor).IsEqualTo("ms");
        await Assert.That(result.secretEditorProtected).IsTrue();
        await Assert.That(result.itemTitleRendered).IsTrue();
        await Assert.That(result.uniqueDuplicateDetected).IsTrue();
        await Assert.That(result.groupAutoExpanded).IsTrue();
        await Assert.That(result.copiedPublicKey).IsTrue();
        await Assert.That(result.secretCopySuppressed).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task DefinitionExplorerViewInspectsStoreProjectReadOnlyWithoutCreatingWorkspace()
    {
        var result = await DesktopHeadless.Session.Dispatch(async () =>
        {
            using var shell = DesktopTestContext.Root(storeProvider: new FakeStoreProvider());
            await shell.Loader.LoadStoreAsync().ConfigureAwait(continueOnCapturedContext: true);
            var card = shell.Loader.StoreCatalog.Projects.Single();
            await shell.Loader.InspectStoreProjectCommand.ExecuteAsync(card).ConfigureAwait(continueOnCapturedContext: true);

            var window = new MainWindow { DataContext = shell, Width = 1280, Height = 820 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var explorer = window.FindNamedControl<DefinitionExplorerView>("DefinitionExplorer");
                var developmentLabel = explorer?.GetVisualDescendants().OfType<TextBlock>()
                    .SingleOrDefault(text => text.Text == "Development");
                return (
                    explorerOpen: shell.Loader.Explorer.IsOpen,
                    explorerVisible: explorer?.IsVisible == true,
                    sectionCount: shell.Loader.Explorer.Sections.Count,
                    outputCount: shell.Loader.Explorer.Outputs.Count,
                    developmentVisible: developmentLabel?.IsVisible == true,
                    formStillNull: shell.Workspace.Form is null,
                    stillOnOpenStage: shell.Navigation.Layout.Stage == DesktopWorkspaceStage.Open);
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(result.explorerOpen).IsTrue();
        await Assert.That(result.explorerVisible).IsTrue();
        await Assert.That(result.sectionCount).IsGreaterThanOrEqualTo(1);
        await Assert.That(result.outputCount).IsGreaterThanOrEqualTo(1);
        await Assert.That(result.developmentVisible).IsTrue();
        await Assert.That(result.formStillNull).IsTrue();
        await Assert.That(result.stillOnOpenStage).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task ExplorerRendersReachOnTheCorrespondingFieldInArabic()
    {
        Definition definition = DefinitionSourceCodec.ParseJson("""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"5c11a8f3-8d95-4b23-b1dc-8e2f6308339d","revision":1},
             "project":{"id":"desktop.reach","name":"Desktop reach"},"applicationVersions":["1"],
             "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},"properties":{
               "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public"}},
               "service.name":{"type":"string","x-configurator":{"sensitivity":"public"}},
               "notes":{"type":"string","x-configurator":{"sensitivity":"public"}}}},
             "outputs":{"config.json":{"id":"config","format":"json","projection":{"op":"object","members":{
               "enabled":{"op":"copy","reference":{"scope":"root","path":"/enabled"}},
               "name":{"op":"copy","reference":{"scope":"root","path":"/service.name"},
                 "when":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}}}}}}
            """u8.ToArray());

        var fields = await DesktopHeadless.Session.Dispatch(() =>
        {
            using var shell = DesktopTestContext.Root();
            shell.Loader.Explorer.Show(definition, new Configurator.Desktop.Resources.DesktopStrings("ar"));
            var window = new MainWindow
            {
                DataContext = shell,
                Width = 1280,
                Height = 820,
                FlowDirection = Avalonia.Media.FlowDirection.RightToLeft
            };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                return window.GetVisualDescendants().OfType<TextBlock>()
                    .Where(text => text.IsEffectivelyVisible && text.DataContext is DefinitionExplorerViewModel.FieldItem)
                    .ToLookup(text => ((DefinitionExplorerViewModel.FieldItem)text.DataContext!).WireKey,
                        text => (text.Text, text.FlowDirection, text.Focusable));
            }
            finally { window.Close(); }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(fields["enabled"].Select(item => item.Text)).Contains("يصل إلى المخرجات دائمًا");
        await Assert.That(fields["service.name"].Select(item => item.Text)).Contains("يصل إلى المخرجات بشروط");
        await Assert.That(fields["notes"].Select(item => item.Text)).Contains("لا يصل إلى المخرجات");
        await Assert.That(fields["service.name"].Any(item => item is
            ("يصل إلى المخرجات بشروط", Avalonia.Media.FlowDirection.RightToLeft, false))).IsTrue();
        await Assert.That(fields["service.name"].Any(item => item is
            ("service.name", Avalonia.Media.FlowDirection.LeftToRight, false))).IsTrue();
    }

    [Test]
    public async Task ExplorerConfigureRequiresDiscardConsentBeforeReplacingPreparedWorkspace()
    {
        using var shell = DesktopTestContext.Root(storeProvider: new FakeStoreProvider());
        await Assert.That(await shell.Loader.LoadDefinitionBytesNonInteractiveAsync(DesktopApplicationTests.Definition()).ConfigureAwait(continueOnCapturedContext: true)).IsTrue();
        var original = shell.Workspace.Form!;
        original.EditValue(["owner", "name"], "synthetic-explorer-private-edit");
        await shell.Publisher.PrepareSelectionAsync().ConfigureAwait(continueOnCapturedContext: true);
        var preparation = shell.Publisher.Preparation;
        await Assert.That(preparation).IsNotNull();

        await shell.Loader.LoadStoreAsync().ConfigureAwait(continueOnCapturedContext: true);
        var project = shell.Loader.StoreCatalog.Projects.Single();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.ConfirmWorkspaceDiscard = _ =>
        {
            requested.TrySetResult();
            return decision.Task;
        };

        await shell.Loader.InspectStoreProjectCommand.ExecuteAsync(project).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Loader.Explorer.IsOpen).IsTrue();
        shell.Loader.Explorer.ConfigureCommand.Execute(null);
        try { await requested.Task.WaitAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true); }
        finally { decision.TrySetResult(result: false); }
        await shell.ActiveCompletion.WaitAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Workspace.Form).IsSameReferenceAs(original);
        await Assert.That(shell.Publisher.Preparation).IsSameReferenceAs(preparation);
        await Assert.That(original.Snapshot().Values["owner"].GetProperty("name").GetString())
            .IsEqualTo("synthetic-explorer-private-edit");

        shell.ConfirmWorkspaceDiscard = _ => Task.FromResult(result: true);
        await shell.Loader.InspectStoreProjectCommand.ExecuteAsync(project).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(shell.Loader.Explorer.IsOpen).IsTrue();
        shell.Loader.Explorer.ConfigureCommand.Execute(null);
        await shell.ActiveCompletion.WaitAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(ReferenceEquals(objA: shell.Workspace.Form, objB: original)).IsFalse();
        await Assert.That(shell.Navigation.Layout.IsConfigure).IsTrue();
        await Assert.That(shell.Publisher.Preparation).IsNull();
        await Assert.That(original.Snapshot).Throws<ObjectDisposedException>();
    }

    private sealed class RecordingClipboard : ISecretClipboardService
    {
        public List<string> CopiedValues { get; } = [];
        public Task<bool> CopyAsync(string value)
        {
            CopiedValues.Add(value);
            return Task.FromResult(result: true);
        }
    }

    private sealed class NoDialogs : IStorageDialogService
    {
        public Task<StorageSelection<Uri>> SelectAsync(DesktopPathSelectionKind kind, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<Uri>(StorageSelectionStatus.Cancelled));
        public Task<StorageSelection<BoundedFileInput>> ReadImportAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StorageSelection<BoundedFileInput>(StorageSelectionStatus.Cancelled));
    }

    private sealed class FakeStoreProvider : IDefinitionStoreProvider
    {
        private static readonly byte[] DefinitionBytes = ViewModels.DefinitionEditingTests.Definition().CanonicalBytes.ToArray();

        public Task<IReadOnlyList<DefinitionStoreProject>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DefinitionStoreProject>>(
            [
                new DefinitionStoreProject
                {
                    ProjectId = "synthetic-store-app",
                    ApplicationId = "synthetic-store-app",
                    FamilyId = Guid.Parse("7cb18fb4-3795-4b09-ab10-e9286b7c0f01"),
                    Name = "Synthetic Store App",
                    Description = "Synthetic preview definition",
                    Tags = ["service"],
                    Revisions =
                    [
                        new DefinitionStoreRevision
                        {
                            Revision = 1,
                            SoftwareVersion = "1.0",
                            Development = true,
                            CompatibleVersions = ["1.0"],
                            Title = "Rev 1",
                            Digest = "synthetic-sha"
                        }
                    ]
                }
            ]);

        public Task<DefinitionStoreResult> OpenAsync(string projectId, long revision, CancellationToken cancellationToken = default) =>
            Task.FromResult<DefinitionStoreResult>(new DefinitionStoreSuccess(DefinitionSourceCodec.ParseJson(DefinitionBytes)));
    }
}
