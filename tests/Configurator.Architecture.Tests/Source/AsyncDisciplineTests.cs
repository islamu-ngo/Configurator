using System.Reflection;
using System.Runtime.CompilerServices;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Presentation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Configurator.Architecture.Tests;

internal sealed class AsyncDisciplineTests
{
    [Test]
    public async Task LibraryOperationsKeepCancellationLast()
    {
        Assembly[] libraries = [typeof(ArtifactDigest).Assembly, typeof(ProtectedArtifactWriter).Assembly,
            typeof(PresentationWorkspace).Assembly];
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var violations = new List<string>();
        foreach (Type type in libraries.SelectMany(assembly => assembly.GetTypes()))
            foreach (MethodInfo method in type.GetMethods(declared))
            {
                if (method.IsSpecialName || type.IsDefined(typeof(CompilerGeneratedAttribute))
                    || method.IsDefined(typeof(CompilerGeneratedAttribute))) continue;
                Type result = method.ReturnType;
                if (result.IsGenericType) result = result.GetGenericTypeDefinition();
                if (result != typeof(Task) && result != typeof(Task<>) && result != typeof(ValueTask)
                    && result != typeof(ValueTask<>) && result != typeof(IAsyncEnumerable<>)) continue;

                ParameterInfo[] parameters = method.GetParameters();
                int token = Array.FindIndex(parameters, parameter => parameter.ParameterType == typeof(CancellationToken));
                if (token >= 0)
                {
                    if (token != parameters.Length - 1) violations.Add($"{type.FullName}.{method}");
                    continue;
                }

                // Internal work can carry its generation token through the operation state.
                if (!type.IsVisible || !method.IsPublic) continue;
                if (typeof(IAsyncDisposable).IsAssignableFrom(type) && method.Name == nameof(IAsyncDisposable.DisposeAsync)
                    && result == typeof(ValueTask) && parameters.Length == 0) continue;

                // The workspace creates its own generation token. Cancellation and settlement must finish once requested.
                if (type == typeof(PresentationWorkspace) && method.ReturnType == typeof(Task) &&
                    (method == type.GetMethod(nameof(PresentationWorkspace.ExecuteAsync), [typeof(Guid)]) ||
                     method == type.GetMethod(nameof(PresentationWorkspace.RequestCancellationAsync), Type.EmptyTypes) ||
                     method == type.GetMethod(nameof(PresentationWorkspace.WaitForPendingOperationsAsync), Type.EmptyTypes))) continue;
                violations.Add($"{type.FullName}.{method}");
            }

        await Assert.That(violations).IsEmpty().Because($"\n{string.Join('\n', violations)}");
    }

    [Test]
    public async Task MaintainedProductUsesVoidAsyncOnlyAtContainedEventBoundaries()
    {
        string[] findings = ProductConventionSources.Findings(FindUncontainedAsyncVoid);

        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task AsyncVoidRequiresAnEventSubscriptionAndTopLevelContainment()
    {
        const string source = """
            class Samples
            {
                event EventHandler? Changed;
                async void Unregistered(object? sender, EventArgs args)
                {
                    try { await Task.Yield(); } catch { }
                }
                async void Uncontained(object? sender, EventArgs args) => await Task.Yield();
                async void Handler(object? sender, EventArgs args)
                {
                    try { await Task.Yield(); } catch { }
                }
                async Task ReturningTask() => await Task.Yield();
                void Attach()
                {
                    Changed += Uncontained;
                    Changed += Handler;
                    Changed += async (_, _) => { try { await Task.Yield(); } catch { } };
                    Changed += async (_, _) => await Task.Yield();
                    Action callback = async () => await Task.Yield();
                    Func<Task> returnsTask = async () => await Task.Yield();
                    async void Local() => await Task.Yield();
                }
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindUncontainedAsyncVoid);

        await Assert.That(findings).IsEquivalentTo([
            "Canary.cs:4:16: async void method 'Unregistered' requires an event subscription and top-level containment",
            "Canary.cs:8:16: async void method 'Uncontained' requires an event subscription and top-level containment",
            "Canary.cs:19:20: async void callback requires an event subscription and top-level containment",
            "Canary.cs:20:27: async void callback requires an event subscription and top-level containment",
            "Canary.cs:22:20: async void local function 'Local' requires an event subscription and top-level containment"
        ]);
    }

    private static IEnumerable<string> FindUncontainedAsyncVoid(SyntaxNode root, SemanticModel model)
    {
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case MethodDeclarationSyntax method when method.Modifiers.Any(SyntaxKind.AsyncKeyword)
                    && model.GetDeclaredSymbol(method) is { ReturnsVoid: true } symbol:
                    if (!IsContained(method.Body, model) || !IsSubscribed(symbol, model.Compilation))
                        yield return Report(method.Identifier, $"method '{method.Identifier.ValueText}'");
                    break;
                case LocalFunctionStatementSyntax local when local.Modifiers.Any(SyntaxKind.AsyncKeyword)
                    && model.GetDeclaredSymbol(local) is { ReturnsVoid: true } localSymbol:
                    if (!IsContained(local.Body, model) || !IsSubscribed(localSymbol, model.Compilation))
                        yield return Report(local.Identifier, $"local function '{local.Identifier.ValueText}'");
                    break;
                case AnonymousFunctionExpressionSyntax callback when callback.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword):
                    var target = model.GetTypeInfo(callback).ConvertedType as INamedTypeSymbol;
                    ExpressionSyntax expression = callback;
                    while (expression.Parent is ParenthesizedExpressionSyntax parenthesized)
                        expression = parenthesized;
                    var assignment = expression.Parent as AssignmentExpressionSyntax;
                    ExpressionSyntax? eventTarget = assignment?.IsKind(SyntaxKind.AddAssignmentExpression) == true
                        && assignment.Right == expression ? assignment.Left : null;
                    bool subscribed = eventTarget is not null && model.GetSymbolInfo(eventTarget).Symbol is IEventSymbol;
                    if (target?.DelegateInvokeMethod?.ReturnsVoid == true && (!subscribed || !IsContained(callback.Block, model)))
                        yield return Report(callback.AsyncKeyword, "callback");
                    else if (eventTarget is not null && target?.DelegateInvokeMethod is null &&
                        model.GetTypeInfo(eventTarget).Type is null or IErrorTypeSymbol)
                        yield return ProductConventionSources.At(callback.AsyncKeyword,
                            "unresolved async event callback; cannot verify a Task-returning delegate or a contained void event handler");
                    break;
            }
        }
    }

    private static bool IsContained(BlockSyntax? body, SemanticModel model) =>
        body?.Statements is [TryStatementSyntax boundary]
        && boundary.Catches.Any(clause => clause.Filter is null && ProductConventionSources.IsBroadCatch(clause, model));

    private static bool IsSubscribed(IMethodSymbol method, Compilation compilation) =>
        compilation.SyntaxTrees.Any(tree => tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Any(assignment => assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                && IsSubscription(compilation.GetSemanticModel(tree), assignment, method)));

    private static bool IsSubscription(SemanticModel model, AssignmentExpressionSyntax assignment, IMethodSymbol method) =>
        model.GetSymbolInfo(assignment.Left).Symbol is IEventSymbol
        && model.GetSymbolInfo(assignment.Right).Symbol is IMethodSymbol handler
        && SymbolEqualityComparer.Default.Equals(x: method, y: handler.OriginalDefinition);

    private static string Report(SyntaxToken token, string callback) =>
        ProductConventionSources.At(token, $"async void {callback} requires an event subscription and top-level containment");
}
