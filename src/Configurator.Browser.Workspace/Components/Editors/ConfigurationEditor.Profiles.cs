namespace Configurator.Browser.Components.Editors;

using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private ConfigurationVaultPanel? _vaultPanel;
    private BrowserProfileVaultController? _vaultController;

    private bool _profileRenderPending;
    private void OnProfileVaultChanged() => VaultPanelBindings.Changed(this);

    private static class VaultPanelBindings
    {
        internal static BrowserProfileVaultController CreateProfileVaultController(ConfigurationEditor editor, DefinitionFormModel form)
        {
            BrowserWorkspaceAuthority authority = editor._authority;
            var controller = new BrowserProfileVaultController(
                editor.Definition, form,
                editor.Javascript,
                editor.Registry,
                () => authority.Capture(form),
                () => authority.Ready);
            controller.Changed += editor.OnProfileVaultChanged;
            return controller;
        }

        internal static void RetireProfileVault(ConfigurationEditor editor)
        {
            BrowserProfileVaultController? controller = editor._vaultController;
            editor._vaultController = null;
            if (controller is null) return;
            controller.Changed -= editor.OnProfileVaultChanged;
            controller.RetireSynchronously();
            editor._outputRetirement = Task.WhenAll(editor._outputRetirement, editor._lifetime.ObserveRetirementAsync([controller.DisposeAsync().AsTask()]));
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
        }

        internal static void Changed(ConfigurationEditor editor)
        {
            if (editor._disposed) return;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            if (editor._profileRenderPending) return;
            editor._profileRenderPending = true;
            _ = editor.InvokeAsync(() =>
            {
                editor._profileRenderPending = false;
                if (!editor._disposed) editor.StateHasChanged();
            });
        }
    }
}
