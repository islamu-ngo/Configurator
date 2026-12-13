using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Configurator.Architecture.Tests;

internal sealed class BlockingCallTests
{
    [Test]
    public async Task MaintainedProductDoesNotSynchronouslyWait()
    {
        string[] findings = ProductConventionSources.Findings(FindBlockingCalls);

        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task BlockingCallsAreDistinguishedFromAsyncAndNonblockingLookalikes()
    {
        const string source = """
            using Jobs = System.Threading.Tasks.Task;
            using static System.Threading.Thread;
            class Samples
            {
                record Outcome(int Result) { internal void Wait() { } }
                async Task Work(Task<int> job, ValueTask<int> value, SemaphoreSlim gate, Outcome fake)
                {
                    job.Wait();
                    Jobs.WaitAll(job);
                    _ = job.Result;
                    _ = value.ConfigureAwait(false).GetAwaiter().GetResult();
                    var awaiter = job.GetAwaiter();
                    _ = awaiter.GetResult();
                    Sleep(1);
                    _ = gate.Wait(1);
                    _ = gate.Wait(0, CancellationToken.None);
                    _ = gate.Wait(timeout: TimeSpan.Zero);
                    fake.Wait();
                    _ = fake.Result;
                    _ = await job;
                    await gate.WaitAsync();
                }
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindBlockingCalls);

        await Assert.That(findings).IsEquivalentTo([
            "Canary.cs:8:13: blocking call 'Wait'",
            "Canary.cs:9:14: blocking call 'WaitAll'",
            "Canary.cs:10:17: blocking property 'Result'",
            "Canary.cs:11:54: blocking call 'GetResult'",
            "Canary.cs:13:21: blocking call 'GetResult'",
            "Canary.cs:14:9: blocking call 'Sleep'",
            "Canary.cs:15:18: blocking call 'Wait'"
        ]);
    }

    private static IEnumerable<string> FindBlockingCalls(SyntaxNode root, SemanticModel model)
    {
        foreach (SimpleNameSyntax name in root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (name.Identifier.ValueText is "Result" && model.GetSymbolInfo(name).Symbol is IPropertySymbol property
                && FrameworkType(property.ContainingType) is "System.Threading.Tasks.Task`1" or "System.Threading.Tasks.ValueTask`1")
            {
                yield return ProductConventionSources.At(name.Identifier, "blocking property 'Result'");
            }

            if (name.Identifier.ValueText is not ("GetResult" or "Wait" or "WaitAll" or "WaitAny" or
                "WaitOne" or "Sleep" or "Join" or "WaitForExit" or "WaitForInputIdle"))
                continue;
            SyntaxNode access = name.Parent switch
            {
                MemberAccessExpressionSyntax member when member.Name == name => member,
                MemberBindingExpressionSyntax binding => binding,
                _ => name
            };
            if (access.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != access)
                continue;

            if (model.GetOperation(invocation) is IInvocationOperation operation)
            {
                if (IsBlocking(operation))
                    yield return ProductConventionSources.At(name.Identifier, $"blocking call '{name.Identifier.ValueText}'");
            }
            else if (name.Identifier.ValueText == "GetResult" && access is MemberAccessExpressionSyntax
            {
                Expression: InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" }
                } getAwaiter
            } && model.GetTypeInfo(getAwaiter).Type is null or IErrorTypeSymbol)
            {
                // An unavailable platform/dependency reference must not turn a direct sync-over-async bridge green.
                yield return ProductConventionSources.At(name.Identifier, "unresolved synchronous 'GetAwaiter().GetResult()' call");
            }
        }
    }

    private static bool IsBlocking(IInvocationOperation operation)
    {
        IMethodSymbol method = operation.TargetMethod;
        return (FrameworkType(method.ContainingType), method.Name) switch
        {
            ("System.Threading.Tasks.Task", "Wait" or "WaitAll" or "WaitAny") => true,
            ("System.Threading.Thread", "Sleep" or "Join") => true,
            ("System.Diagnostics.Process", "WaitForExit" or "WaitForInputIdle") => true,
            ("System.Threading.WaitHandle", "WaitOne" or "WaitAll" or "WaitAny")
                or ("System.Threading.SemaphoreSlim" or "System.Threading.ManualResetEventSlim" or "System.Threading.CountdownEvent", "Wait")
                => !operation.Arguments.Any(IsZeroTimeout),
            ({ } awaiter, "GetResult") => awaiter is
                "System.Runtime.CompilerServices.TaskAwaiter" or
                "System.Runtime.CompilerServices.TaskAwaiter`1" or
                "System.Runtime.CompilerServices.ValueTaskAwaiter" or
                "System.Runtime.CompilerServices.ValueTaskAwaiter`1" or
                "System.Runtime.CompilerServices.ConfiguredTaskAwaitable+ConfiguredTaskAwaiter" or
                "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter" or
                "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter" or
                "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
            _ => false
        };
    }

    private static bool IsZeroTimeout(IArgumentOperation argument) =>
        argument.Parameter?.Name is "millisecondsTimeout" or "timeout"
        && (argument.Value.ConstantValue is { HasValue: true, Value: 0 }
            || argument.Value is IFieldReferenceOperation { Field.Name: "Zero" } field
            && FrameworkType(field.Field.ContainingType) == "System.TimeSpan");

    private static string? FrameworkType(INamedTypeSymbol type) =>
        type.ContainingAssembly.Name is "System.Private.CoreLib" or "System.Runtime" or "System.Threading" or
            "System.Threading.Thread" or "System.Diagnostics.Process"
            ? type.ContainingType is { } outer ? $"{FrameworkType(outer)}+{type.MetadataName}"
                : $"{type.ContainingNamespace}.{type.MetadataName}"
            : null;
}
