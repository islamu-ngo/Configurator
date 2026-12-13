namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserIncrementalMountTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task EveryBranchSharesTheYieldAllowanceIncludingReadonlyAndLiteralRoots(bool readOnly, bool literalRoot)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject configuration = Group(new JsonObject { ["first"] = StringGroup(18), ["second"] = StringGroup(18) });
        configuration["readOnly"] = readOnly;
        if (literalRoot) configuration["additionalProperties"] = new JsonObject
        {
            ["type"] = "string",
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
        };
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, WithConfiguration(configuration)));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        int expectedFields = literalRoot ? 39 : 38;
        int mounted = component.FindComponents<ConfigurationField>().Count;

        await Assert.That(mounted).IsEqualTo(6);
        await Assert.That(Pending(component)).IsNull();
        bool initialBoundary = true;
        while (Busy(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(frame.Kind).IsEqualTo(initialBoundary ? "nextFrame" : "nextTask");
            initialBoundary = false;
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
            int current = component.FindComponents<ConfigurationField>().Count;
            await Assert.That(current - mounted).IsLessThanOrEqualTo(10);
            mounted = current;
        }

        await Assert.That(mounted).IsEqualTo(expectedFields);
        await Assert.That(component.FindAll("[data-field$='.setting17'] input")).Count().IsEqualTo(2);
        await Assert.That(component.FindAll("[data-field$='.setting17'] input")
            .All(input => input.HasAttribute("disabled") == readOnly)).IsTrue();
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task CollectionRemovalRetiresHeldDescendantsAndKeepsSurvivingEditors(bool map, bool literalRoot)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var collection = new JsonObject
        {
            ["type"] = map ? "object" : "array",
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
            [map ? "additionalProperties" : "items"] = StringGroup(18)
        };
        JsonObject configuration = Group(new JsonObject { ["items"] = collection });
        if (literalRoot)
            configuration = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = configuration,
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
            };
        string[] collectionPath = literalRoot ? ["group", "items"] : ["items"];
        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, WithConfiguration(configuration)));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionFormModel form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        if (literalRoot)
            await component.InvokeAsync(() => form.AddMapEntry(DefinitionPath.FromSegments([]), "group")).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => form.SetValue(DefinitionPath.FromSegments(collectionPath),
            JsonSerializer.SerializeToElement(map ? (object)new Dictionary<string, object> { ["first"] = new { }, ["second"] = new { } }
                : new object[] { new { }, new { } }))).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        string survivor = map ? "second" : "1";
        var retained = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual([.. collectionPath, survivor, "setting0"])).Instance;
        string retainedIdentity = form.GetEditorIdentity(DefinitionPath.FromSegments([.. collectionPath, survivor, "setting0"]));
        var removed = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual([.. collectionPath, map ? "first" : "0", "setting0"])).Instance;
        object retiredInput = removed.CaptureInput();
        await component.InvokeAsync(() =>
        {
            if (map) form.AddMapEntry(DefinitionPath.FromSegments(collectionPath), "third");
            else form.AddListItem(DefinitionPath.FromSegments(collectionPath));
        }).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);

        await component.InvokeAsync(() =>
        {
            if (map) form.EditValue(DefinitionPath.FromSegments([.. collectionPath, "first"]), null);
            else form.RemoveListItem(DefinitionPath.FromSegments(collectionPath), 0);
        }).ConfigureAwait(continueOnCapturedContext: true);
        long revision = form.InputRevision;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => InvokeInputAsync(retiredInput, "synthetic-retired-row")).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        string currentSurvivor = map ? "second" : "0";
        await Assert.That(form.GetEditorIdentity(DefinitionPath.FromSegments([.. collectionPath, currentSurvivor, "setting0"])))
            .IsEqualTo(retainedIdentity);
        await Assert.That(component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual([.. collectionPath, currentSurvivor, "setting0"])).Instance)
            .IsSameReferenceAs(retained);
        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(literalRoot ? 41 : 39);
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.Markup).DoesNotContain("synthetic-retired-row");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task DeepCorrectionKeepsItsFocusIntentUntilTheTargetActuallyMounts()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject branch = Group(new JsonObject { ["target"] = new JsonObject { ["type"] = "string" } });
        for (int index = 11; index >= 0; index--)
            branch = Group(new JsonObject { ["level" + index] = branch });
        Definition definition = WithConfiguration(Group(new JsonObject { ["settings"] = branch, ["others"] = StringGroup(36) }));
        using var form = new DefinitionFormModel(definition.Preparation);
        string[] focusPath = ["settings", .. Enumerable.Range(start: 0, count: 12).Select(index => "level" + index), "target"];
        var component = context.Render<ConfigurationSectionFields>(parameters => parameters
            .Add(item => item.Form, form).Add(item => item.Fields, form.Validate().Fields)
            .Add(item => item.FocusField, "settings").Add(item => item.FocusPath, focusPath)
            .Add(item => item.FocusGeneration, 1));
        await Assert.That(component.FindAll("[data-field$='.target'] input")).IsEmpty();
        await Assert.That(Pending(component)).IsNull();
        int mounted = component.FindComponents<ConfigurationField>().Count;
        await Assert.That(mounted).IsEqualTo(6);
        int beforeFocus = frames.FocusCalls;

        while (Busy(component))
        {
            Frame frame = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(frame.Release).ConfigureAwait(continueOnCapturedContext: true);
            int current = component.FindComponents<ConfigurationField>().Count;
            await Assert.That(current - mounted).IsLessThanOrEqualTo(10);
            mounted = current;
        }

        await Assert.That(mounted).IsEqualTo(51);
        var target = component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(focusPath));
        await Assert.That(target.FindAll("input")).Count().IsEqualTo(1);
        await Assert.That(target.Instance.FocusFirstControl).IsTrue();
        await Assert.That(frames.FocusCalls).IsEqualTo(beforeFocus + 1);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task LiteralBranchReplacementCannotResumeItsRetiredDescendantFrameOrInput()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject source = JsonNode.Parse(BrowserRootEditingTests.Definition("Conformance.RootVariant").CanonicalBytes.Span)!.AsObject();
        foreach ((JsonNode? branch, int index) in source["configuration"]!["oneOf"]!.AsArray().Select((branch, index) => (branch, index)))
        {
            var shape = branch!.AsObject();
            shape["properties"] = new JsonObject
            {
                ["mode"] = new JsonObject
                {
                    ["type"] = "string",
                    ["const"] = index == 0 ? "disk" : "queue",
                    ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                },
                ["settings"] = StringGroup(36)
            };
            shape["required"] = new JsonArray("mode", "settings");
            // The compiled member order names the replaced properties; the rewritten branch keeps authored order.
            (shape["x-configurator"] as JsonObject)?.Remove("propertyOrder");
        }
        var component = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, WithConfiguration(source["configuration"]!.DeepClone().AsObject())));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserRootEditingTests.Choose(component, [], "0").ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var previous = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(field => field.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance;
        object oldInput = previous.CaptureInput();
        string previousIdentity = previous.Form.GetEditorIdentity(DefinitionPath.FromSegments(["settings", "setting0"]));

        await BrowserRootEditingTests.Choose(component, [], "1").ConfigureAwait(continueOnCapturedContext: true);
        long revision = previous.Form.InputRevision;
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => InvokeInputAsync(oldInput, "synthetic-retired-branch")).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(previous.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(previous.Form.Snapshot().Values["mode"].GetString()).IsEqualTo("queue");
        await Assert.That(previous.Form.GetEditorIdentity(DefinitionPath.FromSegments(["settings", "setting0"])))
            .IsNotEqualTo(previousIdentity);
        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(39);
        await Assert.That(component.Markup).DoesNotContain("synthetic-retired-branch");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task NestedConsentRevocationRejectsHeldMountAndRetiredInputBeforeReconsent()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        context.ComponentFactories.Add<ConfigurationField, BrowserCredentialEntryTests.EmittedInputField>();
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject secret = StringGroup(36);
        secret["x-configurator"]!["sensitivity"] = "secret";
        var component = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, WithConfiguration(Group(new JsonObject { ["settings"] = secret }))));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        var field = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(item => item.Instance.Path.SequenceEqual(["settings", "setting0"]));
        await field.Find("input").InputAsync(new ChangeEventArgs { Value = "synthetic-nested-secret" }).ConfigureAwait(continueOnCapturedContext: true);
        var currentField = component.FindComponents<BrowserCredentialEntryTests.EmittedInputField>()
            .Single(item => item.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance;
        object oldInput = currentField.CaptureInput();
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);

        await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => InvokeInputAsync(oldInput, "synthetic-late-nested-secret")).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-configuration-mount] input")).IsEmpty();
        await Assert.That(component.Markup).DoesNotContain("synthetic-nested-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-late-nested-secret");
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await Assert.That(component.Find("[data-field='settings.setting0'] input").GetAttribute("value")).IsEqualTo("");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task ScalarEditsKeepMountedDescendantsAndDoNotSpendAnotherInitialAllowance()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        var component = context.Render<ConfigurationEditor>(parameters => parameters
            .Add(item => item.Definition, WithConfiguration(Group(new JsonObject { ["settings"] = StringGroup(36) }))));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        Frame obsolete = await frames.NextAsync().ConfigureAwait(continueOnCapturedContext: true);
        var field = component.FindComponents<ConfigurationField>()
            .Single(item => item.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance;
        long revision = field.Form.InputRevision;
        int focusCalls = frames.FocusCalls;
        await Assert.That(Pending(component)).IsNull();

        await component.Find("[data-field='settings.setting0'] input").InputAsync(new ChangeEventArgs { Value = "synthetic-current-input" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(obsolete.Release).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindComponents<ConfigurationField>()).Count().IsEqualTo(6);
        await Assert.That(Pending(component)).IsEqualTo(31);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(item => item.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance).IsSameReferenceAs(field);
        await Assert.That(field.Form.InputRevision).IsEqualTo(revision + 1);
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Find("[data-field='settings.setting0'] input").GetAttribute("value")).IsEqualTo("synthetic-current-input");
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task AddingADeepRowKeepsFocusUntilItsFirstEditableDescendantMounts()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject item = Group(new JsonObject { ["target"] = new JsonObject { ["type"] = "string" } });
        for (int index = 0; index < 12; index++) item = Group(new JsonObject { ["nested"] = item });
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition,
            WithConfiguration(Group(new JsonObject { ["items"] = new JsonObject { ["type"] = "array", ["items"] = item } }))));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        await component.InvokeAsync(() => form.SupplyList(DefinitionPath.FromSegments(["items"]))).ConfigureAwait(continueOnCapturedContext: true);
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);
        int focusCalls = frames.FocusCalls;

        await component.Find("[data-action='add-item']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-field$='.target'] input")).IsEmpty();
        await Assert.That(Busy(component)).IsTrue();
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["items", "0"])).Instance.FocusFirstControl).IsTrue();
        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-field$='.target'] input")).Count().IsEqualTo(1);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.Count > 0 && field.Instance.Path[^1] == "target").Instance.FocusFirstControl).IsTrue();
        await Assert.That(frames.FocusCalls).IsEqualTo(focusCalls + 1);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task OneContainerYieldsBeforeMountingAllDescendantInputs()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var frames = new FrameBoundary(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(frames);
        JsonObject source = JsonNode.Parse(Definition().CanonicalBytes.Span)!.AsObject();
        JsonObject container = source["configuration"]!.DeepClone().AsObject();
        container["required"] = new JsonArray(Enumerable.Range(start: 0, count: 36)
            .Select(index => (JsonNode?)JsonValue.Create("setting" + index)).ToArray());
        source["familyId"] = "0a7d90e5-0c84-4cc0-9464-e6be8239cc65";
        source["configuration"] = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("settings"),
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
            ["properties"] = new JsonObject { ["settings"] = container }
        };
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));

        var component = context.Render<ConfigurationEditor>(parameters =>
            parameters.Add(item => item.Definition, definition));
        await StartAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        int initialInputs = component.FindAll("[data-configuration-mount] input").Count;
        await Assert.That(initialInputs).IsGreaterThan(0);
        await Assert.That(initialInputs).IsLessThan(36);
        await Assert.That(Busy(component)).IsTrue();
        var first = component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance;
        long revision = first.Form.InputRevision;

        await CompleteAsync(component, frames).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(component.FindAll("[data-configuration-mount] input")).Count().IsEqualTo(36);
        await AssertCompleteAsync(component).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(first.Form.InputRevision).IsEqualTo(revision);
        await Assert.That(component.FindComponents<ConfigurationField>()
            .Single(field => field.Instance.Path.SequenceEqual(["settings", "setting0"])).Instance).IsSameReferenceAs(first);
    }

    private static Definition Definition(bool advancedTail = false, bool secret = false, string prefix = "setting",
        long revision = 1, bool sectioned = false)
    {
        JsonObject source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!.AsObject();
        var properties = new JsonObject();
        for (int index = 0; index < 36; index++)
            properties[prefix + index] = new JsonObject
            {
                ["type"] = "string",
                ["title"] = "Setting " + index,
                ["x-configurator"] = new JsonObject
                {
                    ["sensitivity"] = secret && index == 1 ? "secret" : "public",
                    ["detail"] = advancedTail && index >= 4 ? "advanced" : "basic"
                }
            };
        source["revision"] = revision;
        source["configuration"] = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
            ["properties"] = properties
        };
        source.Remove("presentation");
        if (sectioned)
            source["presentation"] = JsonNode.Parse("""
                {"defaultJourney":"all","navigation":"sections","sections":[
                  {"id":"first","title":"First section","pointers":["/setting0","/setting1","/setting2","/setting3","/setting4","/setting5","/setting6","/setting7","/setting8","/setting9","/setting10","/setting11","/setting12","/setting13","/setting14","/setting15","/setting16","/setting17"]},
                  {"id":"second","title":"Second section","pointers":["/setting18","/setting19","/setting20","/setting21","/setting22","/setting23","/setting24","/setting25","/setting26","/setting27","/setting28","/setting29","/setting30","/setting31","/setting32","/setting33","/setting34","/setting35"]}],
                 "journeys":[
                  {"id":"all","title":"All settings","sections":["first","second"]}]}
                """);
        source["artifacts"]![0]!["projection"] = JsonNode.Parse("""{"op":"literal","value":{}}""");
        source["requiredCapabilities"] = new JsonArray("projection.literal", "schema.object", "schema.string");
        return DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    private static Definition WithConfiguration(JsonObject configuration)
    {
        var source = new JsonObject
        {
            ["$schema"] = "urn:islamu:configurator:authoring:v0.0.1",
            ["identity"] = new JsonObject { ["familyId"] = "0a7d90e5-0c84-4cc0-9464-e6be8239cc65", ["revision"] = 1 },
            ["project"] = new JsonObject { ["id"] = "synthetic.mount", ["name"] = "Synthetic mount" },
            ["applicationVersions"] = new JsonArray("1"),
            ["configuration"] = configuration,
            ["outputs"] = new JsonObject
            {
                ["configuration.json"] = new JsonObject
                {
                    ["id"] = "config",
                    ["format"] = "json",
                    ["projection"] = new JsonObject { ["op"] = "literal", ["value"] = new JsonObject() }
                }
            }
        };
        return DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
    }

    private static Definition RowDefinition() => WithConfiguration(Group(new JsonObject
    {
        ["items"] = new JsonObject
        {
            ["type"] = "array",
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" },
            ["items"] = Group(new JsonObject
            {
                ["weight"] = new JsonObject
                {
                    ["type"] = "integer",
                    ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
                }
            })
        }
    }));

    private static JsonObject StringGroup(int count)
    {
        var properties = new JsonObject();
        for (int index = 0; index < count; index++)
            properties["setting" + index] = new JsonObject
            {
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
            };
        return Group(properties);
    }

    private static JsonObject Group(JsonObject properties) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray(properties.Select(property => (JsonNode?)JsonValue.Create(property.Key)).ToArray()),
        ["properties"] = properties,
        ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
    };
}
