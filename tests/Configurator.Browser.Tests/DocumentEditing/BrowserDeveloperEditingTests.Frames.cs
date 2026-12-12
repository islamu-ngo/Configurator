namespace Configurator.Browser.Tests;

using System.Text.Json;
using Bunit;
using Configurator.Presentation;

internal sealed partial class BrowserDeveloperEditingTests
{
    [Test]
    public async Task SourceMountFrameSeparatesAcquisitionFromEngineMount()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        form.EditValue(["hostname"], "accepted.test");
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        engine.FrameRelease = new();
        var component = Render(context, form);
        await engine.FrameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            await Assert.That(engine.Active).IsFalse();
            await Assert.That(component.Find("[data-developer-editor]").ParentElement!.GetAttribute("aria-busy")).IsEqualTo("true");
        }
        finally
        {
            await component.InvokeAsync(() => { engine.FrameRelease.TrySetResult(); }).ConfigureAwait(continueOnCapturedContext: true);
        }
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(engine.Active).IsTrue();
        await Assert.That(engine.MountSource!.All(value => value == 0)).IsTrue();
        using var mounted = JsonDocument.Parse(engine.CurrentText);
        await Assert.That(mounted.RootElement.GetProperty("values").GetProperty("hostname").GetString()).IsEqualTo("accepted.test");
        await Assert.That(component.Instance.IsDirty).IsFalse();
        await Assert.That(form.Snapshot().Values["hostname"].GetString()).IsEqualTo("accepted.test");
    }

    [Test]
    [Arguments("revoke")]
    [Arguments("edit")]
    [Arguments("replacement")]
    [Arguments("cancel")]
    public async Task SourceMountFrameRejectsChangedAuthority(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        using var replacement = new DefinitionFormModel(BrowserFixture.Revision(2).Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        engine.FrameRelease = new();
        var component = Render(context, form);
        await engine.FrameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        try
        {
            if (transition == "revoke") await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "edit") await component.InvokeAsync(() => form.EditValue(["hostname"], "new.test")).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "replacement")
                await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Form, replacement))).ConfigureAwait(continueOnCapturedContext: true);
            else await Click(component, "developer-cancel").ConfigureAwait(continueOnCapturedContext: true);
        }
        finally
        {
            await component.InvokeAsync(() => { engine.FrameRelease.TrySetResult(); }).ConfigureAwait(continueOnCapturedContext: true);
        }

        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.MountCount).IsEqualTo(0);
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
        await Assert.That(replacement.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task RetiredCallbackCannotResurrectPendingWork()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await engine.Mounted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        ConfigurationDeveloper callback = engine.Owner!;
        long generation = engine.Generation;
        await component.InvokeAsync(component.Instance.RetireAsync).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => callback.OnEditorChangedAsync(generation: generation, version: 2, dirty: true, historyLimited: false)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Instance.IsDirty).IsFalse();
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(engine.Active).IsFalse();
    }

    [Test]
    public async Task PreviewFrameAcknowledgesBeforeSourceAcquisition()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        engine.FrameStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.FrameRelease = new();
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true));
        try
        {
            await engine.FrameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() => { }).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(engine.ReadStarted.Task.IsCompleted).IsFalse();
            await Assert.That(component.Find("[data-developer-editor]").ParentElement!.GetAttribute("aria-busy")).IsEqualTo("true");
            await Assert.That(component.Find("[data-action='developer-cancel']").HasAttribute("disabled")).IsFalse();
            await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
            await Assert.That(form.Snapshot().Values).IsEmpty();
        }
        finally { await component.InvokeAsync(() => engine.FrameRelease.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.FindAll("[data-developer-preview]").Count).IsEqualTo(1);
        await Assert.That(engine.LastRead!.All(value => value == 0)).IsTrue();
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    public async Task PreviewPublicationServesCancellationBeforePublishing()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        engine.TaskRelease = new();
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true));
        try
        {
            await engine.TaskStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(engine.LastRead!.All(value => value == 0)).IsTrue();
            await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
            await Assert.That(form.Snapshot().Values).IsEmpty();
            await Click(component, "developer-cancel").ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { await component.InvokeAsync(() => engine.TaskRelease.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
        await Assert.That(form.Snapshot().Values).IsEmpty();
    }

    [Test]
    [Arguments("cancel")]
    [Arguments("edit")]
    public async Task ApplyFrameAllowsRetirementBeforeCommit(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        engine.FrameStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.FrameRelease = new();
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true));
        try
        {
            await engine.FrameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(engine.FreezeStarted.Task.IsCompleted).IsFalse();
            await Assert.That(form.Snapshot().Values).IsEmpty();
            if (transition == "cancel") await Click(component, "developer-cancel").ConfigureAwait(continueOnCapturedContext: true);
            else await component.InvokeAsync(() => engine.ChangeAsync(Pending.Replace(oldValue: "pending.test", newValue: "newer.test", StringComparison.Ordinal))).ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { await component.InvokeAsync(() => engine.FrameRelease.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(component.FindAll("[data-developer-preview]")).IsEmpty();
        await Assert.That(engine.Active).IsEqualTo(transition == "edit");
        if (transition == "edit") await Assert.That(engine.CurrentText).Contains("newer.test");
    }

    [Test]
    public async Task ApplyFrameCompletionCannotClearNewerPreviewBusyState()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true);
        engine.FrameStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource oldFrame = new();
        engine.FrameRelease = oldFrame;
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task oldApply = actions.Start(async () =>
            await Click(component, "developer-apply").ConfigureAwait(continueOnCapturedContext: true));
        Task? newerPreview = null;
        try
        {
            await engine.FrameStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() => engine.ChangeAsync(Pending.Replace(oldValue: "pending.test", newValue: "newer.test", StringComparison.Ordinal))).ConfigureAwait(continueOnCapturedContext: true);
            engine.FrameRelease = null;
            engine.ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.ReadRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            newerPreview = actions.Start(async () =>
                await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true));
            await engine.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await component.InvokeAsync(() => oldFrame.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
            await oldApply.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
            await Assert.That(component.Find("[data-developer-editor]").ParentElement!.GetAttribute("aria-busy")).IsEqualTo("true");
            await Assert.That(form.Snapshot().Values).IsEmpty();
        }
        finally
        {
            await component.InvokeAsync(() => oldFrame.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
            if (engine.ReadRelease is not null) engine.ReadRelease.TrySetResult();
        }
        if (newerPreview is not null) await newerPreview.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(engine.CurrentText).Contains("newer.test");
        await Assert.That(component.FindAll("[data-developer-preview]").Count).IsEqualTo(1);
    }

    [Test]
    [Arguments("revoke")]
    [Arguments("clear")]
    [Arguments("replacement")]
    [Arguments("dispose")]
    [Arguments("cancel")]
    public async Task RetirementFencesLateReadAndClearsTransferredBytes(string transition)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        using var replacement = new DefinitionFormModel(BrowserFixture.Revision(2).Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        var component = Render(context, form);
        await component.InvokeAsync(() => engine.ChangeAsync(Pending)).ConfigureAwait(continueOnCapturedContext: true);
        engine.ReadRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new PendingBrowserActions();
        await using var actionsLifetime = actions.ConfigureAwait(continueOnCapturedContext: true);
        Task pending = actions.Start(async () =>
            await Click(component, "developer-preview").ConfigureAwait(continueOnCapturedContext: true));
        await engine.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        ConfigurationDeveloper callback = engine.Owner!;
        long generation = engine.Generation;
        try
        {
            if (transition == "revoke") await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "clear") await component.InvokeAsync(() => form.ClearPrivateState()).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "replacement")
                await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Form, replacement))).ConfigureAwait(continueOnCapturedContext: true);
            else if (transition == "dispose") await component.InvokeAsync(async () => await component.Instance.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);
            else await Click(component, "developer-cancel").ConfigureAwait(continueOnCapturedContext: true);
        }
        finally { engine.ReadRelease.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await component.InvokeAsync(() => callback.OnEditorChangedAsync(generation: generation, version: 99, dirty: true, historyLimited: true)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.LastRead!.All(value => value == 0)).IsTrue();
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(replacement.Snapshot().Values).IsEmpty();
    }

    [Test]
    [Arguments("revoke", "import")]
    [Arguments("dispose", "import")]
    [Arguments("replacement", "import")]
    [Arguments("revoke", "bridge")]
    [Arguments("dispose", "bridge")]
    [Arguments("replacement", "bridge")]
    public async Task RetiredInitializationReleasesLateHandleWithoutMounting(string transition, string boundary)
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var form = Form();
        var engine = Boundary(context);
        await using var engineLifetime = engine.ConfigureAwait(continueOnCapturedContext: true);
        using var replacement = new DefinitionFormModel(BrowserFixture.Revision(2).Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        if (boundary == "import") engine.ImportRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        else engine.BridgeRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var component = Render(context, form);
        await (boundary == "import" ? engine.ImportStarted.Task : engine.BridgeStarted.Task).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        if (transition == "revoke") await component.InvokeAsync(() => form.SetSecretEntryEnabled(enabled: false)).ConfigureAwait(continueOnCapturedContext: true);
        else if (transition == "dispose") await component.InvokeAsync(async () => await component.Instance.DisposeAsync().ConfigureAwait(continueOnCapturedContext: true)).ConfigureAwait(continueOnCapturedContext: true);
        else await component.InvokeAsync(() => component.Render(parameters => parameters.Add(item => item.Form, replacement))).ConfigureAwait(continueOnCapturedContext: true);
        int priorDisposals = engine.DisposeCount;
        await component.InvokeAsync(() => (boundary == "import" ? engine.ImportRelease : engine.BridgeRelease)!.TrySetResult()).ConfigureAwait(continueOnCapturedContext: true);
        await engine.LateHandleDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(engine.Active).IsFalse();
        await Assert.That(engine.MountCount).IsEqualTo(0);
        await Assert.That(engine.DisposeCount).IsGreaterThan(priorDisposals);
        await Assert.That(component.Instance.HasWork).IsFalse();
        await Assert.That(form.Snapshot().Values).IsEmpty();
        await Assert.That(replacement.Snapshot().Values).IsEmpty();
    }
}
