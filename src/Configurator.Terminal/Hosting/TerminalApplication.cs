namespace Configurator.Terminal.Hosting;

using Configurator.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Presentation;
using Configurator.Terminal.Buffers;
using Configurator.Terminal.Lifetime;
using Configurator.Terminal.Operations;
using Configurator.Terminal.Views.Windows;
using global::Terminal.Gui.App;

internal sealed class TerminalApplication(PresentationSession session, Definition? definition, LocalEnvWorkspace? local = null)
{
    internal int Run()
    {
        if (!WorkspaceId.TryCreate("definition", out WorkspaceId id))
            throw new InvalidOperationException("terminal-workspace-id-invalid");
        using var releaseForm = definition is null ? null : new DefinitionFormModel(definition.Preparation);
        DefinitionFormModel form = releaseForm ?? local?.Form
            ?? throw new InvalidOperationException("terminal-definition-selection-required");
        using var secret = new TerminalSecretBuffer(262144, urlSafeOnly: false);
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        TerminalPartialSaveProbe? partialSave = definition is null ? null : TerminalPartialSaveProbe.Bind(definition);
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Directory.GetCurrentDirectory(),
            outcomeObserver: partialSave is null ? null : partialSave.ObserveOutcome, local: local);
#else
        using var operation = new TerminalArtifactOperation(form, new ProtectedArtifactWriter(), Directory.GetCurrentDirectory(),
            local: local);
#endif
        using var workspace = session.CreateWorkspace(id, operation);
        workspace.Activate();
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        Configurator.Engineering.MeasureNativePreparation.ObserveLoopCadence(
            inherited: Application.MaximumIterationsPerSecond, frameworkDefault: Application.DefaultMaximumIterationsPerSecond);
#endif
        // Dispatch and drawing can occupy separate iterations before terminal output completes.
        Application.MaximumIterationsPerSecond = 120;
        using IApplication app = Application.Create();
        app.Init();
        using var window = new TerminalWindow(app, workspace, operation, secret,
            profiles: definition is null ? null : new(definition, form));
#if CONFIGURATOR_NATIVE_IMPORT_PROBE
        partialSave?.Attach(window);
#endif
        using var signals = new TerminalSignalScope(secret, window.RequestStopFromSignal);
        app.Run(window);
        return window.ExitCode;
    }
}
