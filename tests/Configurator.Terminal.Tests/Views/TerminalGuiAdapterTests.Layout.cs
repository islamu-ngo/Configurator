namespace Configurator.Terminal.Tests;

using System.Drawing;
using System.Globalization;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal;
using global::Terminal.Gui.Input;
using global::Terminal.Gui.Text;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

internal sealed partial class TerminalGuiAdapterTests
{
    [Test]
    [NotInParallel]
    public async Task RtlLocaleAlignsMetadataWithoutReversingLatinFallback()
    {
        using var harness = new Harness(initialize: true, manualDispatch: true);
        long revision = harness.Form.InputRevision;
        string name = harness.Form.Snapshot().Values["name"].GetString()!;
        await harness.ChangeView(() => harness.Form.SelectLocale("ar")).ConfigureAwait(continueOnCapturedContext: true);
        Label label = harness.Window.SubViews.OfType<Label>()
            .Single(item => item.Text.StartsWith("1/", StringComparison.Ordinal));
        await Assert.That(label.TextDirection).IsEqualTo(TextDirection.LeftRight_TopBottom);
        await Assert.That(label.TextAlignment).IsEqualTo(Alignment.End);
        await Assert.That(harness.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(harness.Form.Snapshot().Values["name"].GetString()).IsEqualTo(name);
    }

    [Test]
    [NotInParallel]
    public async Task WorkspaceLocaleOverridesHostAndRefreshesChrome()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ar");
            using var harness = new Harness(manualDispatch: true);
            string englishTitle = harness.Window.Title;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using var english = new Harness();
            await Assert.That(englishTitle).IsEqualTo(english.Window.Title);
            string englishStatus = harness.Window.StatusText;
            await harness.ChangeView(() => harness.Form.SelectLocale("ar")).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(harness.Window.Title).IsNotEqualTo(englishTitle);
            await Assert.That(harness.Window.StatusText).IsNotEqualTo(englishStatus);
            Label artifact = harness.Window.SubViews.OfType<Label>()
                .Single(label => label.Text.Contains("config.json", StringComparison.Ordinal));
            await Assert.That(artifact.Text).Contains(TerminalStrings.Get(key: "Selected", locale: "ar"));
            await Assert.That(english.Window.Title).IsEqualTo(englishTitle);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Test]
    [NotInParallel]
    public async Task EnglishAndArabicResourcesResolveAllCurrentControls()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            string[] keys =
            [
                "WindowTitle", "ImportFile", "Close", "Ready", "Limitations", "TerminalTooSmall",
                "InvalidSecret", "SecretCommandsDisabled", "InvalidOutput", "Cancelled", "Writing",
                "Choose", "Previous",
                "Next", "ApplyField", "PreviousItem", "NextItem", "RemoveItem", "AddItem", "Artifact",
                "SelectOutput", "Selected", "NotSelected", "ImportSelected", "ImportReady",
                "ImportFailed", "NextOutcome", "NotAttempted", "PartialBundle", "ManualRecovery",
                "PreparePreview", "SaveProtected", "PreviewReady", "DraftInvalid",
                "ProtectedDraftSaved", "ProtectedDraftFailed", "ValidateDraft", "ClearPrivate",
                "PrivateCleared", "InputChanged", "NoFields", "NextAttempt", "PublicationAttempt",
                "PublicationUnknown", "PublicationInProgress", "PublicationFailed", "PublicationCleanupFailed",
                "StageConfigure", "StageReview", "StageFiles", "ProfilesTask", "Sections",
                "StatusBarSections", "StatusBarFind", "StatusBarDoc", "StatusBarKeys", "StatusBarClose",
                "ShortcutsTitle", "ShortcutsReference", "MarkReviewedAction", "SectionReviewedStatus",
                "NamingHumanized", "NamingTechnical", "FindFields", "DocumentEditor", "UndoAction", "ChoiceList",
                "DialogApply", "DialogPreview", "DialogCancel", "DocumentTooLarge", "DocumentStale",
                "SecretOptions", "SecretGeneratorTitle", "SecretLengthLabel", "SecretBytesLabel",
                "SecretForbiddenLabel", "SecretPreviewLabel", "SecretPreviewAction",
                "SecretEntropyReady", "SecretEntropyLow", "SecretInvalidBounds", "SecretApplied"
            ];
            foreach (string culture in new[] { "en", "ar" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                await Assert.That(keys.All(key => TerminalStrings.Get(key: key, locale: culture) != key
                    && !string.IsNullOrWhiteSpace(TerminalStrings.Get(key: key, locale: culture)))).IsTrue();
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Test]
    [NotInParallel]
    public async Task LongPublicScalarLaysOutAsOneRowAndRetainsCompletePreparedOutput()
    {
        Task regression = Task.Run(async () =>
        {
            string initial = new('x', 65536);
            var source = EditingSource("""
                "payload":{"title":"Payload","type":"string",
                  "x-configurator":{"sensitivity":"public","initialValue":""}}
                """);
            source["configuration"]!["properties"]!["payload"]!["x-configurator"]!["initialValue"] = initial;
            source["localization"] = System.Text.Json.Nodes.JsonNode.Parse("""
                {"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{}}}}
                """);
            source["outputs"]!["config.json"]!["projection"] = System.Text.Json.Nodes.JsonNode.Parse("""
                {"op":"object","members":{
                  "a":{"op":"copy","reference":{"scope":"root","path":"/payload"}},
                  "b":{"op":"copy","reference":{"scope":"root","path":"/payload"}},
                  "c":{"op":"copy","reference":{"scope":"root","path":"/payload"}},
                  "d":{"op":"copy","reference":{"scope":"root","path":"/payload"}}}}
                """);
            using var form = new DefinitionFormModel(DefinitionSourceCodec.ParseJson(
                System.Text.Encoding.UTF8.GetBytes(source.ToJsonString())).Preparation);
            using var harness = new Harness(initialize: true, form: form, manualDispatch: true);
            var window = harness.Window;
            var laidOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.SubViewsLaidOut += (_, _) => laidOut.TrySetResult();
            window.BeginInit();
            window.EndInit();
            window.Frame = new Rectangle(x: 0, y: 0, width: 120, height: 40);
            window.ApplyViewportPolicy(window.Frame.Size);
            bool resolved = window.Layout(window.Frame.Size);
            await laidOut.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

            await Assert.That(resolved).IsTrue();
            await Assert.That(window.PublicInput.Visible).IsTrue();
            await Assert.That(window.PublicInput.Frame.Height).IsEqualTo(1);
            await Assert.That(window.SubViews.Where(view => view.Visible && view != window.PublicInput)
                .All(view => Rectangle.Intersect(a: view.Frame, b: window.PublicInput.Frame) is { Width: 0 } or { Height: 0 }))
                .IsTrue();
            await Assert.That(window.PublicInput.Text).IsEqualTo(initial);
            window.PublicInput.InsertionPoint = 137;
            await Assert.That(form.SelectLocale("ar")).IsTrue();
            harness.DrainCallbacks();
            await Assert.That(window.PublicInput.Text).IsEqualTo(initial);
            await Assert.That(window.PublicInput.InsertionPoint).IsEqualTo(137);

            string edited = initial[..^1] + "y";
            window.PublicInput.Text = edited;
            await Assert.That(window.CommitField()).IsTrue();
            await Assert.That(form.Snapshot().Values["payload"].GetString()).IsEqualTo(edited);
            window.Prepare();
            await window.PreparationCompletion.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            harness.DrainCallbacks();
            await Assert.That(harness.Operation.IsPrepared).IsTrue();
            using var bundle = Configurator.Core.Artifacts.DefinitionBundleComposer.Compose(
                form.Definition, ["config"], form.Snapshot());
            await Assert.That(bundle.Succeeded).IsTrue();
            string expected = "{\"a\":\"" + edited + "\",\"b\":\"" + edited +
                "\",\"c\":\"" + edited + "\",\"d\":\"" + edited + "\"}";
            await Assert.That(System.Text.Encoding.UTF8.GetString(bundle.Artifacts.Single().Bytes.Span))
                .IsEqualTo(expected);
        });
        await regression.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [NotInParallel]
    [Arguments("en")]
    [Arguments("ar")]
    public async Task MinimumOuterViewportKeepsEveryActionReachable(string locale)
    {
        using var form = TerminalDefinitionFixture.Form();
        form.SelectLocale(locale);
        using var harness = new Harness(initialize: true, form: form);
        var window = harness.Window;
        window.BeginInit();
        window.EndInit();
        window.Frame = new Rectangle(x: 0, y: 0, width: 80, height: 24);
        foreach (TerminalWorkbenchStage stage in Enum.GetValues<TerminalWorkbenchStage>())
        {
            window.SetStage(stage);
            window.ApplyViewportPolicy(window.Viewport.Size);
            foreach (View view in window.SubViews) view.SetRelativeLayout(window.GetContentSize());
            if (stage == TerminalWorkbenchStage.Configure)
                await Assert.That(window.PublicInput.Visible).IsTrue();
            View[] controls = window.SubViews.Where(view => view.CanFocus && view.Visible && view.Enabled).ToArray();
            await Assert.That(controls.OfType<Button>().Any(button =>
                button.Text == TerminalStrings.Get(key: "ProfilesTask", locale: locale))).IsTrue();
            await Assert.That(controls.Length).IsGreaterThan(0);
            foreach (View control in controls)
            {
                await Assert.That(control.SetFocus()).IsTrue();
                await Assert.That(window.Viewport.Contains(control.Frame)).IsTrue();
            }
            await Assert.That(controls.SelectMany((left, index) => controls.Skip(index + 1)
                .Select(right => Rectangle.Intersect(a: left.Frame, b: right.Frame)))
                .All(rectangle => rectangle.Width == 0 || rectangle.Height == 0)).IsTrue();
        }
    }

    [Test]
    public async Task SmallViewportHidesEditingAndNormalViewportRestoresNativeControls()
    {
        using var harness = new Harness();
        var window = harness.Window;
        window.BeginInit();
        window.EndInit();

        window.Frame = new Rectangle(x: 0, y: 0, width: 75, height: 19);
        window.ApplyViewportPolicy(window.Frame.Size);
        await Assert.That(window.SubViews.Where(view => view.CanFocus && view.Visible)).IsEmpty();
        await Assert.That(window.SubViews.OfType<Label>().Any(view =>
            view.Visible && view.Text == TerminalStrings.Get("TerminalTooSmall"))).IsTrue();
        await Assert.That(window.SectionNavigator.Visible).IsFalse();

        window.Frame = new Rectangle(x: 0, y: 0, width: 80, height: 24);
        window.ApplyViewportPolicy(window.Frame.Size);
        foreach (View view in window.SubViews)
            await Assert.That(view.SetRelativeLayout(window.Viewport.Size)).IsTrue();
        await Assert.That(window.PublicInput.Visible).IsTrue();
        await Assert.That(window.SectionNavigator.Visible).IsFalse();
        await Assert.That(window.SubViews.OfType<Button>().Single(button =>
            button.Text == TerminalStrings.Get("Sections")).Visible).IsTrue();

        window.Frame = new Rectangle(x: 0, y: 0, width: 100, height: 30);
        window.ApplyViewportPolicy(window.Frame.Size);
        foreach (View view in window.SubViews)
            await Assert.That(view.SetRelativeLayout(window.Viewport.Size)).IsTrue();
        await Assert.That(window.PublicInput.Visible).IsTrue();
        await Assert.That(window.MaskedInput.Visible).IsFalse();
        await Assert.That(window.SectionNavigator.Visible).IsTrue();
        await Assert.That(window.SectionNavigator.Frame.Width).IsEqualTo(32);
        await Assert.That(window.SubViews.OfType<Button>().Single(button =>
            button.Text == TerminalStrings.Get("Sections")).Visible).IsFalse();
        await Assert.That(window.SubViews.OfType<Button>().Where(view => view.Visible)
            .All(button => button.CanFocus)).IsTrue();
        View[] focusable = window.SubViews.Where(view => view.CanFocus && view.Visible).ToArray();
        await Assert.That(focusable.SelectMany((left, index) => focusable.Skip(index + 1)
            .Select(right => Rectangle.Intersect(a: left.Frame, b: right.Frame)))
            .All(rectangle => rectangle.Width == 0 || rectangle.Height == 0)).IsTrue();
    }

    [Test]
    [NotInParallel]
    public async Task NativeButtonsDoNotOverwriteAdjacentStatusOrArtifactLabels()
    {
        using var harness = new Harness(initialize: true);
        harness.Window.BeginInit();
        harness.Window.EndInit();
        foreach (Size size in new[] { new Size(width: 80, height: 24), new Size(width: 100, height: 30) })
        {
            foreach (TerminalWorkbenchStage stage in Enum.GetValues<TerminalWorkbenchStage>())
            {
                harness.Window.SetStage(stage);
                harness.Window.Frame = new Rectangle(Point.Empty, size);
                harness.Window.ApplyViewportPolicy(harness.Window.Frame.Size);
                foreach (View view in harness.Window.SubViews)
                    view.SetRelativeLayout(harness.Window.Viewport.Size);
                View[] labels = harness.Window.SubViews.OfType<Label>().Where(label => label.Visible).ToArray();
                View[] buttons = harness.Window.SubViews.OfType<Button>().Where(button => button.Visible).ToArray();
                foreach (View button in buttons)
                    await Assert.That(button.Viewport.Height).IsGreaterThan(0);
                string[] overlaps = buttons.SelectMany(button => labels.Where(label =>
                        Rectangle.Intersect(a: button.Frame, b: label.Frame) is { Width: > 0, Height: > 0 })
                    .Select(label => $"{size}/{stage} {button.Text}:{button.Frame} intersects {label.Text}:{label.Frame}")).ToArray();
                await Assert.That(overlaps).IsEmpty();
            }
        }
    }

    [Test]
    [NotInParallel]
    public async Task TypedKeysReachMaskedFieldAndCannotRestoreHistoryAfterNavigation()
    {
        using var harness = new Harness(initialize: true, empty: true);
        harness.Window.Frame = new Rectangle(x: 0, y: 0, width: 100, height: 30);
        harness.Window.ApplyViewportPolicy(harness.Window.Frame.Size);
        foreach (View view in harness.Window.SubViews)
            view.SetRelativeLayout(harness.Window.Viewport.Size);
        await Assert.That(harness.Window.PublicInput.SetFocus()).IsTrue();
        harness.Window.PublicInput.Text = "sample";
        harness.Window.MoveField(1);
        await Assert.That(harness.Window.MaskedInput.Secret).IsTrue();
        await Assert.That(harness.Window.MaskedInput.HasFocus).IsTrue();
        foreach (char character in "privateValue")
            await Assert.That(harness.Window.MaskedInput.NewKeyDownEvent(new Key(character))).IsTrue();
        await Assert.That(harness.Window.MaskedInput.Text).DoesNotContain("privateValue");
        await Assert.That(harness.Window.CommitField()).IsTrue();
        await Assert.That(harness.Form.Snapshot().Values["token"].GetString()).IsEqualTo("privateValue");
        harness.Window.MoveField(1);
        await Assert.That(harness.Secret.Count).IsEqualTo(0);
        await Assert.That(harness.Window.MaskedInput.Text).IsEmpty();
        harness.Window.ClearPrivateState();
        await Assert.That(harness.Form.GetFieldEditor("token").Input.Text).IsEmpty();
        await Assert.That(harness.Window.MaskedInput.InvokeCommand(Command.Undo)).IsTrue();
        await Assert.That(harness.Window.MaskedInput.Text).IsEmpty();
    }
}
