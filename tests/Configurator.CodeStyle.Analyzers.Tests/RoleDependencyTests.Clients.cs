namespace Configurator.CodeStyle.Analyzers.Tests;

internal sealed partial class RoleDependencyTests
{
    private const string Workspace = "Configurator.Browser.Workspace";
    private const string Cli = "Configurator.Cli";
    private const string Terminal = "Configurator.Terminal";
    private const string Presentation = "Configurator.Presentation";
    private const string Provider = """
        namespace Configurator.Catalog.Embedded;
        public sealed class EmbeddedDefinitionStoreProvider { }
        """;

    [Test]
    [Arguments(Desktop, "Configurator.Desktop.ViewModels")]
    [Arguments(Desktop, "Configurator.Desktop.Composition")]
    [Arguments(Workspace, "Configurator.Browser.Components.Editors")]
    public async Task UiCannotAcquireAnEmbeddedStore(string assembly, string role)
    {
        var source = $$"""
            using Store = Configurator.Catalog.Embedded.EmbeddedDefinitionStoreProvider;
            namespace {{role}};
            class Consumer { object Create() => new Store(); }
            """;
        await ExpectError(assembly, source, "Store", ("Configurator.Catalog.Embedded", Provider)).ConfigureAwait(false);
    }

    [Test]
    [Arguments(Desktop, "Configurator.Desktop.Composition", "App")]
    [Arguments(Workspace, "Configurator.Browser", "BrowserWorkspaceServices")]
    public async Task StartupCanComposeTheStore(string assembly, string role, string type)
    {
        var source = $$"""
            namespace {{role}};
            class {{type}} { object Create() => new Configurator.Catalog.Embedded.EmbeddedDefinitionStoreProvider(); }
            """;
        await Assert.That(await Analyze(assembly, source, ("Configurator.Catalog.Embedded", Provider))
            .ConfigureAwait(false)).IsEmpty();
    }

    [Test]
    public async Task BatchCannotUseInteractiveState()
    {
        const string source = """
            namespace Configurator.Cli;
            class Batch { object Start() => new Configurator.Presentation.DefinitionFormModel(); }
            """;
        await ExpectError(Cli, source, "DefinitionFormModel",
            (Presentation, "namespace Configurator.Presentation; public class DefinitionFormModel { }"))
            .ConfigureAwait(false);
    }

    [Test]
    [Arguments("System.Console.WriteLine()", "WriteLine")]
    [Arguments("Rendering.Machine.Output.Print()", "Print")]
    public async Task HandlersCannotRender(string expression, string target)
    {
        var source = $$"""
            namespace Configurator.Cli.Rendering.Machine { class Output { public static void Print() { } } }
            namespace Configurator.Cli.Execution.Handlers { class Command { void Execute() => {{expression}}; } }
            """;
        await ExpectError(Cli, source, target).ConfigureAwait(false);
    }

    [Test]
    public async Task HandlersCanReturnOutcomesToRenderers()
    {
        const string source = """
            namespace Configurator.Cli.Execution.Results { class Outcome { } }
            namespace Configurator.Cli.Execution.Handlers { class Command { public Results.Outcome Run() => new(); } }
            namespace Configurator.Cli.Rendering.Human { class Writer { void Render() => System.Console.WriteLine(new Execution.Handlers.Command().Run()); } }
            """;
        await Assert.That(await Analyze(Cli, source).ConfigureAwait(false)).IsEmpty();
    }

    [Test]
    [Arguments("Commands", "Edit")]
    [Arguments("", "DefinitionFormModel")]
    [Arguments("", "DefinitionFieldInput")]
    public async Task ProjectionsCannotRetainMutationAuthority(string role, string type)
    {
        var origin = role.Length == 0 ? Presentation : Presentation + "." + role;
        var source = $$"""
            namespace {{origin}} { class {{type}} { } }
            namespace Configurator.Presentation.Projections { class Projection { void Update({{origin}}.{{type}} input) { } } }
            """;
        await ExpectError(Presentation, source, type).ConfigureAwait(false);
    }

    [Test]
    public async Task ProjectionCanReadCapturedState()
    {
        const string source = """
            namespace Configurator.Presentation.State { record Snapshot(int Count); }
            namespace Configurator.Presentation.Projections { class Projection { int Read(State.Snapshot input) => input.Count; } }
            """;
        await Assert.That(await Analyze(Presentation, source).ConfigureAwait(false)).IsEmpty();
    }

    [Test]
    [Arguments("Storage", "AvaloniaStorageDialogService")]
    [Arguments("Appearance", "DesktopSukiThemeService")]
    public async Task ViewModelsCannotOwnPlatformServices(string role, string service)
    {
        var source = $$"""
            namespace Configurator.Desktop.Platform.{{role}} { class {{service}} { } }
            namespace Configurator.Desktop.ViewModels { class Model { object Resolve() => new Platform.{{role}}.{{service}}(); } }
            """;
        await ExpectError(Desktop, source, service).ConfigureAwait(false);
    }

    [Test]
    public async Task ViewModelsCannotUseTheDispatcher()
    {
        const string source = """
            namespace Configurator.Desktop.ViewModels;
            class Model { object Resolve() => Avalonia.Threading.Dispatcher.UIThread; }
            """;
        await ExpectError(Desktop, source, "UIThread",
            ("Avalonia.Base", "namespace Avalonia.Threading; public class Dispatcher { public static Dispatcher UIThread => new(); }"))
            .ConfigureAwait(false);
    }

    [Test]
    public async Task PresentersCannotRetainWindows()
    {
        const string source = """
            namespace Configurator.Terminal.Views.Windows { class TerminalWindow { } }
            namespace Configurator.Terminal.Presenters { class Editor { void Edit(Views.Windows.TerminalWindow window) { } } }
            """;
        await ExpectError(Terminal, source, "TerminalWindow").ConfigureAwait(false);
    }

    [Test]
    public async Task PresentersCannotConstructWidgets()
    {
        const string source = """
            namespace Configurator.Terminal.Presenters;
            class Editor { object Create() => new global::Terminal.Gui.Views.Button(); }
            """;
        await ExpectError(Terminal, source, "Button", ("Terminal.Gui", "namespace Terminal.Gui.Views; public class Button { }"))
            .ConfigureAwait(false);
    }

    [Test]
    public async Task CoordinatorsCannotRetainAComponent()
    {
        const string source = """
            namespace Configurator.Browser.Components.Editors { class ConfigurationEditor { } }
            namespace Configurator.Browser.Coordination { class Export { void Start(Components.Editors.ConfigurationEditor editor) { } } }
            """;
        await ExpectError(Workspace, source, "ConfigurationEditor").ConfigureAwait(false);
    }

    [Test]
    public async Task CoordinatorsCannotAcquireRenderingAuthority()
    {
        const string source = """
            namespace Configurator.Browser.Coordination;
            class Export { object Start() => new Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder(); }
            """;
        await ExpectError(Workspace, source, "RenderTreeBuilder", ("Microsoft.AspNetCore.Components",
            "namespace Microsoft.AspNetCore.Components.Rendering; public class RenderTreeBuilder { }"))
            .ConfigureAwait(false);
    }

    [Test]
    public async Task OfflinePolicyCannotInvokeJavascript()
    {
        const string source = """
            namespace Configurator.Browser.Policies;
            class Offline { object Start() => Microsoft.JSInterop.JSRuntimeExtensions.InvokeVoidAsync(); }
            """;
        await ExpectError(Workspace, source, "InvokeVoidAsync", ("Microsoft.JSInterop",
            "namespace Microsoft.JSInterop; public static class JSRuntimeExtensions { public static object InvokeVoidAsync() => null; }"))
            .ConfigureAwait(false);
    }

    [Test]
    public async Task BrowserFileInputIsNotRenderingAuthority()
    {
        const string source = """
            namespace Configurator.Browser.Coordination;
            class Reader { void Load(Microsoft.AspNetCore.Components.Forms.IBrowserFile file) { } }
            """;
        await Assert.That(await Analyze(Workspace, source, ("Microsoft.AspNetCore.Components.Web",
            "namespace Microsoft.AspNetCore.Components.Forms; public interface IBrowserFile { }"))
            .ConfigureAwait(false)).IsEmpty();
    }

    [Test]
    [Arguments(Workspace, "Configurator.Browser.Coordination", "Configurator.Browser.Components")]
    [Arguments(Terminal, "Configurator.Terminal.Presenters", "Configurator.Terminal.Views")]
    public async Task ConsumerOwnedPortsCanBeImplementedByViews(string assembly, string role, string views)
    {
        var source = $$"""
            namespace {{role}} { interface ICallback { void Notify(); } class Operation { void Run(ICallback client) => client.Notify(); } }
            namespace {{views}} { class Editor : {{role}}.ICallback { public void Notify() { } } }
            """;
        await Assert.That(await Analyze(assembly, source).ConfigureAwait(false)).IsEmpty();
    }
}
