namespace Configurator.Browser.Components.Configuration;

using Configurator.Browser.Profiles;
using Configurator.Presentation;

public partial class ConfigurationEditor
{
    private long _profileConsentEpoch;
    private ConfigurationVaultPanel? _vaultPanel;
    private BrowserProfileVaultController? _vaultController;

    private sealed class ProfileVault(ConfigurationEditor editor)
    {
        private bool _profileRenderPending;

        private ProfileWorkerAuthority CaptureProfileAuthority() => new()
        {
            WorkspaceId = Guid.ParseExact(input: editor._workspaceLifetime, format: "N"),
            Generation = editor._generation,
            AnswerRevision = editor.CurrentForm?.InputRevision ?? 0,
            ConsentEpoch = editor._profileConsentEpoch,
            ConsentGranted = !editor._disposed && editor._ready &&
                editor.CurrentForm?.SessionPrivacy == DefinitionSessionPrivacy.BrowserSecretsEnabled
        };

        public BrowserProfileVaultController CreateProfileVaultController(DefinitionFormModel form)
        {
            var controller = new BrowserProfileVaultController(
                editor.Definition, form,
                editor.Javascript,
                editor.Registry,
                CaptureProfileAuthority,
                () => !editor._disposed && editor._ready && ReferenceEquals(objA: editor.CurrentForm, objB: form));
            controller.Changed += OnProfileVaultChanged;
            return controller;
        }

        public void RetireProfileVault()
        {
            BrowserProfileVaultController? controller = editor._vaultController;
            editor._vaultController = null;
            if (controller is null) return;
            controller.Changed -= OnProfileVaultChanged;
            controller.RetireSynchronously();
            editor._outputRetirement = Task.WhenAll(editor._outputRetirement, editor._lifetime.ObserveRetirementAsync([controller.DisposeAsync().AsTask()]));
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
        }

        private void OnProfileVaultChanged()
        {
            if (editor._disposed) return;
            editor._navigation?.RefreshWork(editor, editor._navigationLease);
            if (_profileRenderPending) return;
            _profileRenderPending = true;
            _ = editor.InvokeAsync(() =>
            {
                _profileRenderPending = false;
                if (!editor._disposed) editor.StateHasChanged();
            });
        }
    }
}
