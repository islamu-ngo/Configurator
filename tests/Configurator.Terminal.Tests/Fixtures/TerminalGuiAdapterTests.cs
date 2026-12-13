namespace Configurator.Terminal.Tests;

using System.Drawing;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Artifacts;
using Configurator.Presentation;
using global::Terminal.Gui.App;

internal sealed partial class TerminalGuiAdapterTests
{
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
