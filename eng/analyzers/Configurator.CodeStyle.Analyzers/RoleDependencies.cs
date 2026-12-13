using System;
using Microsoft.CodeAnalysis;

namespace Configurator.CodeStyle.Analyzers;

internal readonly struct RoleDependencies(
    string assembly, string source, ISymbol origin, ISymbol reference, bool creation)
{
    private const string Core = "Configurator.Core";
    private const string Cli = "Configurator.Cli";
    private const string Desktop = "Configurator.Desktop";
    private const string Presentation = "Configurator.Presentation";
    private const string Terminal = "Configurator.Terminal";
    private const string Workspace = "Configurator.Browser.Workspace";
    private const string Browser = "Configurator.Browser";
    private const string Embedded = "Configurator.Catalog.Embedded";

    internal static bool AppliesTo(string? name) => name is Core or Cli or Desktop or Presentation or Terminal or Workspace;

    internal INamedTypeSymbol? ForbiddenType(ITypeSymbol type, bool checkArguments)
    {
        if (type is IArrayTypeSymbol array) return ForbiddenType(array.ElementType, checkArguments);
        if (type is not INamedTypeSymbol named) return null;
        if (IsForbidden(named.OriginalDefinition)) return named;

        // Explicit type arguments have their own syntax nodes. Aliases can hide a constructed type.
        if (checkArguments)
        {
            foreach (var argument in named.TypeArguments)
            {
                if (ForbiddenType(argument, true) is { } forbidden) return forbidden;
            }
        }

        return null;
    }

    private bool IsForbidden(INamedTypeSymbol target)
    {
        var library = target.ContainingAssembly?.Name;
        if (library == Embedded && assembly is Desktop or Workspace &&
            target.ToDisplayString() == Embedded + ".EmbeddedDefinitionStoreProvider")
        {
            var declaringType = origin as INamedTypeSymbol ?? origin.ContainingType;
            return declaringType?.ToDisplayString() != (assembly == Desktop
                ? Desktop + ".Composition.App" : Browser + ".BrowserWorkspaceServices");
        }

        return assembly switch
        {
            Core => library == Core && Within(source, Core + ".Definitions") && !Authoring(source) &&
                Authoring(target.ContainingNamespace.ToDisplayString()),
            Cli => library == Presentation || Within(source, Cli + ".Execution.Handlers") &&
                (library == "System.Console" && target.ToDisplayString() == "System.Console" ||
                 library == Cli && Within(target.ContainingNamespace.ToDisplayString(), Cli + ".Rendering")),
            Desktop => Within(source, Desktop + ".ViewModels") && IsPlatformOrView(target, library),
            Presentation => IsLiveTransport(target) || library == Presentation && IsMutation(target),
            Terminal => IsWidget(target, library),
            Workspace => IsRendering(target, library) ||
                Within(source, Browser + ".Policies") && library is not null && Within(library, "Microsoft.JSInterop"),
            _ => false
        };
    }

    private static bool Authoring(string role) =>
        Within(role, Core + ".Definitions.Authoring") || Within(role, Core + ".Authoring");

    private static bool IsPlatformOrView(INamedTypeSymbol target, string? library)
    {
        var role = target.ContainingNamespace.ToDisplayString();
        return library switch
        {
            Desktop => Within(role, Desktop + ".Views") || Within(role, Desktop + ".Platform"),
            "Avalonia.Base" or "Avalonia.Controls" =>
                Within(role, "Avalonia.Threading") || Within(role, "Avalonia.Controls"),
            _ => false
        };
    }

    private bool IsMutation(INamedTypeSymbol target) => Within(source, Presentation + ".Projections") &&
        (Within(target.ContainingNamespace.ToDisplayString(), Presentation + ".Commands") ||
         target.ToDisplayString() is Presentation + ".DefinitionFormModel" or Presentation + ".DefinitionFieldInput");

    private bool IsWidget(INamedTypeSymbol target, string? library)
    {
        var presenter = Within(source, Terminal + ".Presenters");
        if (!presenter && !Within(source, Terminal + ".Operations")) return false;
        var role = target.ContainingNamespace.ToDisplayString();
        return library == Terminal && Within(role, Terminal + ".Views") ||
            library == "Terminal.Gui" && (presenter || Within(role, "Terminal.Gui.Views"));
    }

    private bool IsRendering(INamedTypeSymbol target, string? library)
    {
        if (!Within(source, Browser + ".Coordination")) return false;
        var role = target.ContainingNamespace.ToDisplayString();
        return library switch
        {
            Workspace => Within(role, Browser + ".Components") || Within(role, Browser + ".Pages") ||
                Within(role, Browser + ".Layout"),
            "Microsoft.AspNetCore.Components" => Within(role, "Microsoft.AspNetCore.Components.Rendering") ||
                Within(role, "Microsoft.AspNetCore.Components.RenderTree") ||
                role == "Microsoft.AspNetCore.Components" && target.Name is
                    "ComponentBase" or "IComponent" or "RenderHandle" or "RenderFragment",
            _ => false
        };
    }

    private bool IsLiveTransport(INamedTypeSymbol target) => target.ContainingAssembly?.Name switch
    {
        "System.Net.Http" => creation && target.ContainingNamespace.ToDisplayString() == "System.Net.Http" &&
            target.Name is "HttpClient" or "HttpClientHandler" or "SocketsHttpHandler" or "HttpMessageInvoker",
        "System.Net.NameResolution" => target.ToDisplayString() == "System.Net.Dns" && reference is IMethodSymbol,
        "System.Net.Sockets" => target.ToDisplayString() is "System.Net.Sockets.Socket" or "System.Net.Sockets.TcpClient"
            && reference.Name is "Connect" or "ConnectAsync" or "BeginConnect",
        _ => false
    };

    private static bool Within(string value, string role) =>
        value == role || value.StartsWith(role + ".", StringComparison.Ordinal);
}
