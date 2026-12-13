namespace Configurator.Browser.Tests;

using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Configurator.Core.Definitions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;

internal sealed partial class BrowserWorkspaceLifecycleTests
{
    [Test]
    public async Task ComparisonWithoutAnswersKeepsCustodyUntilConfirmedNavigation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        using var input = new MemoryStream("""{"mode":"single","hostname":"compared.test","credential":"synthetic-navigation-secret"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.LoadAsync(input)).ConfigureAwait(continueOnCapturedContext: true);
        var comparison = form.ImportComparison;
        var navigation = context.Services.GetRequiredService<BrowserNavigationState>();
        await Assert.That(comparison).IsNotNull();
        await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        await Assert.That(navigation.IsActive).IsTrue();

        bool left = true;
        await component.InvokeAsync(async () => left = await navigation.TryLeaveAsync(() => Task.FromResult(result: false)).ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(left).IsFalse();
        await Assert.That(ReferenceEquals(objA: form.ImportComparison, objB: comparison)).IsTrue();
        await component.InvokeAsync(async () => left = await navigation.TryLeaveAsync(() => Task.FromResult(result: true)).ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(left).IsTrue();
        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(navigation.IsActive).IsFalse();
        await Assert.That(context.Services.GetRequiredService<BrowserOfflinePolicy>().IsWorkspaceActive).IsFalse();
        await Assert.That(component.Markup).DoesNotContain("synthetic-navigation-secret");
    }

    [Test]
    [Arguments("purpose")]
    [Arguments("artifact")]
    [Arguments("cancel")]
    [Arguments("clear")]
    [Arguments("replace")]
    [Arguments("navigate")]
    [Arguments("dispose")]
    [Arguments("reconsent")]
    public async Task WorkspaceTransitionsRetireHeldComparisonBeforeLateRead(string transition)
    {
        JsonNode source = JsonNode.Parse(BrowserFixture.Definition.CanonicalBytes.Span)!;
        JsonNode second = source["artifacts"]![0]!.DeepClone();
        second["id"] = "second";
        second["fileName"] = "second.json";
        source["artifacts"]!.AsArray().Add(second);
        Definition definition = DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes(source.ToJsonString()));
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        var form = component.FindComponents<ConfigurationField>()[0].Instance.Form;
        using var stream = new BorrowingStream("""{"mode":"single","hostname":"late.test","credential":"synthetic-retired-comparison"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = definition.Preparation.Artifacts[0].Id }).ConfigureAwait(continueOnCapturedContext: true);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task reading = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(stream)).ConfigureAwait(continueOnCapturedContext: true));
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            switch (transition)
            {
                case "purpose":
                    await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "fill" }).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "artifact":
                    await component.Find("#import-artifact").ChangeAsync(new ChangeEventArgs { Value = "second" }).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "cancel":
                    await component.Find("[data-action='cancel-import-comparison']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "clear":
                    await BrowserFixture.SelectPanelAsync(component, "prepare").ConfigureAwait(continueOnCapturedContext: true);
                    await component.Find("#clear-workspace").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "replace":
                    component.Render(parameters => parameters.Add(item => item.Definition, BrowserFixture.Revision(2)));
                    break;
                case "navigate":
                    await component.InvokeAsync(() => context.Services.GetRequiredService<BrowserNavigationState>()
                        .TryLeaveAsync(() => Task.FromResult(result: true))).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "dispose":
                    await component.InvokeAsync(() => component.Instance.DisposeAsync().AsTask()).ConfigureAwait(continueOnCapturedContext: true);
                    break;
                case "reconsent":
                    await BrowserFixture.SetSecretConsentAsync(component, enabled: false).ConfigureAwait(continueOnCapturedContext: true);
                    await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
                    break;
            }
            await Assert.That(form.ImportComparison).IsNull();
            await Assert.That(stream.BorrowIntact).IsTrue();
        }
        finally { stream.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(form.ImportComparison).IsNull();
        await Assert.That(stream.Captured.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(stream.ReadCount).IsEqualTo(1);
        if (transition != "dispose")
        {
            await Assert.That(component.FindAll("[data-import-comparison]")).IsEmpty();
            await Assert.That(component.Markup).DoesNotContain("synthetic-retired-comparison");
        }
    }

    // A non-cooperative stream owns the destination slice until ReadAsync settles.
    private sealed class BorrowingStream(byte[] bytes) : MemoryStream(bytes)
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ReadCount { get; private set; }
        internal Memory<byte> Captured { get; private set; }
        internal bool BorrowIntact => Captured.Span.StartsWith("synthetic-in-flight"u8);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (++ReadCount > 1) return 0;
            Captured = buffer;
            "synthetic-in-flight"u8.CopyTo(buffer.Span);
            Started.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
            return await base.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        }
    }

    [Test]
    public async Task ReplacedReadAndOldReportCallbacksCannotChangeTheNewestComparison()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        var component = context.Render<ConfigurationEditor>(parameters => parameters.Add(item => item.Definition, BrowserFixture.Definition));
        await BrowserFixture.SetSecretConsentAsync(component, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        using var first = new MemoryStream("""{"mode":"single","hostname":"first.test","credential":"synthetic-first-secret"}"""u8.ToArray());
        await BrowserFixture.OpenWorkspaceUtilityAsync(component, "import").ConfigureAwait(continueOnCapturedContext: true);
        await component.Find("#import-purpose").ChangeAsync(new ChangeEventArgs { Value = "compare" }).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => component.Instance.LoadAsync(first)).ConfigureAwait(continueOnCapturedContext: true);
        var review = component.FindComponent<ConfigurationImportReview>().Instance;
        var form = review.Form;
        var oldReport = form.ImportComparison!;
        var staleAdoption = review.FillFields;
        var staleClear = review.Clear;
        using var older = new HeldReadStream("""{"mode":"single","hostname":"older.test","credential":"synthetic-older-secret"}"""u8.ToArray());
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task reading = actions.Start(async () =>
            await component.InvokeAsync(() => component.Instance.LoadAsync(older)).ConfigureAwait(continueOnCapturedContext: true));
        await older.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        DefinitionImportFacts? newest = null;
        try
        {
            using var current = new MemoryStream("""{"mode":"single","hostname":"newest.test","credential":"synthetic-newest-secret"}"""u8.ToArray());
            await component.InvokeAsync(() => component.Instance.LoadAsync(current)).ConfigureAwait(continueOnCapturedContext: true);
            newest = form.ImportComparison;
            await Assert.That(newest).IsNotNull();
            await component.InvokeAsync(() => staleAdoption.InvokeAsync(oldReport)).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() => staleClear.InvokeAsync(oldReport)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(ReferenceEquals(objA: form.ImportComparison, objB: newest)).IsTrue();
            await Assert.That(form.Snapshot().Values.Count).IsEqualTo(0);
        }
        finally { older.Release.TrySetResult(); }
        await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(ReferenceEquals(objA: form.ImportComparison, objB: newest)).IsTrue();
        await Assert.That(older.Captured.ToArray().All(value => value == 0)).IsTrue();
        await component.Find("[data-action='adopt-import-comparison']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("newest.test");
        await Assert.That(component.Markup).DoesNotContain("synthetic-older-secret");
        await Assert.That(component.Markup).DoesNotContain("synthetic-first-secret");
    }
}
