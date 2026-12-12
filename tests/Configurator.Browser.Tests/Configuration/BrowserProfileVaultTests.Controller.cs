namespace Configurator.Browser.Tests;

using System.Reflection;
using System.Text.Json;
using Bunit;
using Configurator.Browser.Profiles;
using Configurator.Browser.Services;
using Configurator.Core.Definitions;
using Configurator.Core.Profiles;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

internal sealed partial class BrowserProfileVaultTests
{
    [Test]
    public async Task ProfileControllerPreservesWorkerAcrossPanelRemountAndRetiresOnUnmountedRevocation()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var runtime = new ProfileRuntime();
        context.Services.AddSingleton<IJSRuntime>(runtime);
        var packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        BrowserProfileVaultController controller = CreateController(context, packed, form);
        await using var controllerLifetime = controller.ConfigureAwait(continueOnCapturedContext: true);

        IRenderedComponent<ConfigurationVaultPanel> firstPanel = context.Render<ConfigurationVaultPanel>(
            parameters => parameters.Add(item => item.Controller, controller));
        await OpenThroughUiAsync(firstPanel, Container(packed, ProfileProtectionMode.ImportUpgradeOnly)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(form.BrowserProfile).IsNotNull();
        await Assert.That(controller.Fields.Count > 0).IsTrue();
        await Assert.That(firstPanel.FindAll("details[data-profile-panel]")).IsEmpty();

        // Type unsubmitted draft passphrase and reveal it before unmounting the panel.
        await firstPanel.Find("#profile-new-passphrase").InputAsync(new ChangeEventArgs { Value = PortablePassphrase }).ConfigureAwait(continueOnCapturedContext: true);
        await firstPanel.Find("[data-passphrase-toggle='profile-new-passphrase']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(firstPanel.Find("#profile-new-passphrase").GetAttribute("type")).IsEqualTo("text");

        // Unmount the panel (simulating switching End-Dock utilities or overlay transitions).
        firstPanel.Dispose();

        // Worker custody and comparison fields must survive panel unmount.
        WorkerModule worker = runtime.Modules.Single();
        await Assert.That(worker.Retired).IsFalse();
        await Assert.That(form.BrowserProfile).IsNotNull();
        await Assert.That(controller.Fields.Count > 0).IsTrue();

        // Remounting against the same controller preserves worker custody while local passphrases stay wiped.
        IRenderedComponent<ConfigurationVaultPanel> secondPanel = context.Render<ConfigurationVaultPanel>(
            parameters => parameters.Add(item => item.Controller, controller));
        await Assert.That(secondPanel.FindAll("[data-profile-task='active-profile']")).Count().IsEqualTo(1);
        await Assert.That(secondPanel.Find("#profile-new-passphrase").GetAttribute("value") ?? "").IsEqualTo("");
        await Assert.That(secondPanel.Find("#profile-new-passphrase").GetAttribute("type")).IsEqualTo("password");
        await Assert.That(secondPanel.Find("[data-passphrase-toggle='profile-new-passphrase']").GetAttribute("aria-pressed")).IsEqualTo("false");

        // Save snapshot so RecoveryReference exists, then unmount and revoke consent while unmounted.
        await secondPanel.Find("#profile-new-passphrase").InputAsync(new ChangeEventArgs { Value = PortablePassphrase }).ConfigureAwait(continueOnCapturedContext: true);
        await secondPanel.Find("#profile-confirm-passphrase").InputAsync(new ChangeEventArgs { Value = PortablePassphrase }).ConfigureAwait(continueOnCapturedContext: true);
        await secondPanel.Find("[data-action='profile-save']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(controller.RecoveryReference).IsNotNull();

        secondPanel.Dispose();

        // Revoking consent while panel is unmounted must synchronously retire worker and clear RecoveryReference.
        form.SetSecretEntryEnabled(enabled: false);

        await Assert.That(worker.Retired).IsTrue();
        await Assert.That(form.BrowserProfile).IsNull();
        await Assert.That(controller.RecoveryReference).IsNull();
        await Assert.That(controller.Fields).IsEmpty();
    }

    [Test]
    public async Task ProfileControllerTracksIsBusyWipesPassphraseBeforeAwaitAndRetiresOnUnmountedEdit()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var runtime = new ProfileRuntime { Hold = "unlock" };
        context.Services.AddSingleton<IJSRuntime>(runtime);
        var packed = Definition();
        using var form = new DefinitionFormModel(packed.Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        BrowserProfileVaultController controller = CreateController(context, packed, form);
        await using var controllerLifetime = controller.ConfigureAwait(continueOnCapturedContext: true);

        IRenderedComponent<ConfigurationVaultPanel> panel = context.Render<ConfigurationVaultPanel>(
            parameters => parameters.Add(item => item.Controller, controller));
        await SelectVaultAsync(panel, Container(packed, ProfileProtectionMode.ImportUpgradeOnly)).ConfigureAwait(continueOnCapturedContext: true);
        await panel.Find("[data-passphrase-toggle='profile-open-passphrase']").ClickAsync(new MouseEventArgs()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(panel.Find("#profile-open-passphrase").GetAttribute("type")).IsEqualTo("text");

        Task opening = panel.Find("[data-action='profile-open']").ClickAsync(new MouseEventArgs());
        WorkerModule module = runtime.Modules.Single();
        await module.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);

        // While KDF/unlock is still in-flight: IsBusy is true AND view-local passphrase + visibility were already wiped before await!
        await Assert.That(controller.IsBusy).IsTrue();
        await Assert.That(panel.Find("#profile-open-passphrase").GetAttribute("value") ?? "").IsEqualTo("");
        await Assert.That(panel.Find("#profile-open-passphrase").GetAttribute("type")).IsEqualTo("password");

        // Unmount the panel while work is still in-flight, then mutate an answer -> controller retires worker synchronously.
        panel.Dispose();
        form.SetValue(DefinitionPath.Parse("/endpoint"), JsonSerializer.SerializeToElement("edited-while-unmounted"));

        await Assert.That(module.Retired).IsTrue();
        module.Release.TrySetResult();
        await opening.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(controller.IsBusy).IsFalse();
        await Assert.That(controller.Status).IsEqualTo("ProfileCancelled");
        await Assert.That(form.BrowserProfile).IsNull();
    }

    [Test]
    public async Task ProfileControllerEnforcesZeroStringPassphraseBoundaryAndPanelIsSyncDisposableOnly()
    {
        Type controllerType = typeof(BrowserProfileVaultController);
        const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        static bool IsCredential(MemberInfo member) =>
            member.Name.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
            || member.Name.Contains("credential", StringComparison.OrdinalIgnoreCase)
            || member.Name.Contains("confirmation", StringComparison.OrdinalIgnoreCase);

        foreach (FieldInfo field in controllerType.GetFields(AllMembers).Where(IsCredential))
            await Assert.That(field.FieldType).IsNotEqualTo(typeof(string));
        foreach (PropertyInfo property in controllerType.GetProperties(AllMembers).Where(IsCredential))
            await Assert.That(property.PropertyType).IsNotEqualTo(typeof(string));

        // OpenAsync, SaveAsync, and RecoverAsync must accept ONLY ReadOnlyMemory<byte> / collections of ReadOnlyMemory<byte>, never string.
        foreach (string methodName in new[] { nameof(BrowserProfileVaultController.OpenAsync), nameof(BrowserProfileVaultController.SaveAsync), nameof(BrowserProfileVaultController.RecoverAsync) })
        {
            MethodInfo method = controllerType.GetMethods(AllMembers).Single(candidate => candidate.Name == methodName);
            await Assert.That(method.IsAssembly && !method.IsStatic).IsTrue();
            ParameterInfo[] parameters = method.GetParameters();
            await Assert.That(parameters.Any(parameter => parameter.ParameterType == typeof(string))).IsFalse();
            await Assert.That(parameters.Any(parameter =>
                parameter.ParameterType == typeof(ReadOnlyMemory<byte>)
                || parameter.ParameterType == typeof(IReadOnlyList<ReadOnlyMemory<byte>>))).IsTrue();
        }

        // ConfigurationVaultPanel implements IDisposable ONLY (never IAsyncDisposable).
        await Assert.That(typeof(IDisposable).IsAssignableFrom(typeof(ConfigurationVaultPanel))).IsTrue();
        await Assert.That(typeof(IAsyncDisposable).IsAssignableFrom(typeof(ConfigurationVaultPanel))).IsFalse();
    }

    [Test]
    public async Task ProfileControllerDisposesCleanlyBeforeFormDisposalInConfigurationEditor()
    {
        var context = BrowserFixture.Context();
        await using var contextLifetime = context.ConfigureAwait(continueOnCapturedContext: true);
        using var runtime = new ProfileRuntime(context.JSInterop.JSRuntime);
        context.Services.AddSingleton<IJSRuntime>(runtime);
        var packed = Definition();
        IRenderedComponent<ConfigurationEditor> editor = context.Render<ConfigurationEditor>(
            parameters => parameters.Add(item => item.Definition, packed));
        await BrowserFixture.SetSecretConsentAsync(editor, enabled: true).ConfigureAwait(continueOnCapturedContext: true);
        await BrowserFixture.OpenWorkspaceUtilityAsync(editor, "profiles").ConfigureAwait(continueOnCapturedContext: true);
        IRenderedComponent<ConfigurationVaultPanel> panel = editor.FindComponent<ConfigurationVaultPanel>();
        DefinitionFormModel form = panel.Instance.Controller.Form;
        await OpenThroughUiAsync(panel, Container(packed, ProfileProtectionMode.ImportUpgradeOnly)).ConfigureAwait(continueOnCapturedContext: true);
        WorkerModule worker = runtime.Modules.Single();
        await Assert.That(worker.Retired).IsFalse();

        // DiscardAsync must retire controller BEFORE form.Dispose() with zero ObjectDisposedException.
        await editor.InvokeAsync(() => editor.Instance.DiscardAsync()).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(worker.Retired).IsTrue();
    }

    private static BrowserProfileVaultController CreateController(BunitContext context, Definition packed, DefinitionFormModel form)
    {
        Guid workspace = Guid.NewGuid();
        ProfileWorkerAuthority Authority() => new()
        {
            WorkspaceId = workspace,
            Generation = 1,
            AnswerRevision = form.InputRevision,
            ConsentEpoch = 1,
            ConsentGranted = form.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled
        };

        return new BrowserProfileVaultController(
            packed, form,
            context.Services.GetRequiredService<IJSRuntime>(),
            context.Services.GetRequiredService<BrowserDefinitionRegistry>(),
            Authority);
    }
}
