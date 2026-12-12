namespace Configurator.Architecture.Tests;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

internal sealed class PrivateFieldReflectionTests
{
    [Test]
    public async Task CoreTestsDoNotLookUpNamedNonPublicFields()
    {
        string[] findings = ProductConventionSources.CoreTestFindings(FindNamedNonPublicLookups);
        await Assert.That(findings).IsEmpty().Because($"\n{string.Join('\n', findings)}");
    }

    [Test]
    public async Task GuardDistinguishesNamedPrivateLookupsFromPublicAndMetadataQueries()
    {
        const string source = """
            using System.Reflection;
            static class Witness
            {
                const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
                static void Read(Type type, BindingFlags flags)
                {
                    _ = type.GetField("hidden", Hidden);
                    _ = type.GetField("unknown", flags);
                    _ = type?.GetField("conditional-hidden", Hidden);
                    _ = type?.GetField("conditional-visible", BindingFlags.Public | BindingFlags.Instance);
                    _ = type.GetField("visible", BindingFlags.Public | BindingFlags.Instance);
                    _ = type.GetField("visible");
                    _ = type.GetFields(Hidden);
                    _ = new WitnessType().GetField("unrelated", Hidden);
                    _ = type.GetTypeInfo().GetDeclaredField("hidden");
                    _ = new WitnessType().GetDeclaredField("unrelated");
                }
                sealed class WitnessType
                {
                    public object? GetField(string name, BindingFlags flags) => null;
                    public object? GetDeclaredField(string name) => null;
                }
            }
            """;

        string[] findings = ProductConventionSources.Canary(source, FindNamedNonPublicLookups);
        await Assert.That(findings).IsEquivalentTo([
            "Canary.cs:7:18: named field lookup permits non-public fields",
            "Canary.cs:8:18: named field lookup uses unverified binding flags",
            "Canary.cs:9:19: named field lookup permits non-public fields",
            "Canary.cs:15:32: named field lookup permits non-public fields"
        ]);
    }

    private static IEnumerable<string> FindNamedNonPublicLookups(SyntaxNode root, SemanticModel model)
    {
        INamedTypeSymbol? reflectionType = model.Compilation.GetTypeByMetadataName("System.Type");
        INamedTypeSymbol? typeInfo = model.Compilation.GetTypeByMetadataName("System.Reflection.TypeInfo");
        foreach (InvocationExpressionSyntax invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            SimpleNameSyntax? name = invocation.Expression switch
            {
                MemberAccessExpressionSyntax access => access.Name,
                MemberBindingExpressionSyntax binding => binding.Name,
                _ => null
            };
            if (name is null || name.Identifier.ValueText is not ("GetField" or "GetDeclaredField") ||
                model.GetOperation(invocation) is not IInvocationOperation operation)
                continue;

            INamedTypeSymbol owner = operation.TargetMethod.ContainingType;
            if (operation.TargetMethod.Name == "GetDeclaredField")
            {
                if (SymbolEqualityComparer.Default.Equals(x: owner, y: typeInfo))
                    yield return ProductConventionSources.At(name.Identifier, "named field lookup permits non-public fields");
                continue;
            }

            if (!SymbolEqualityComparer.Default.Equals(x: owner, y: reflectionType) || operation.Arguments.Length != 2)
                continue;

            var flags = operation.Arguments.Single(argument => argument.Parameter?.Ordinal == 1).Value.ConstantValue;
            if (flags is not { HasValue: true, Value: int mask })
                yield return ProductConventionSources.At(name.Identifier, "named field lookup uses unverified binding flags");
            else if ((mask & (int)BindingFlags.NonPublic) != 0)
                yield return ProductConventionSources.At(name.Identifier, "named field lookup permits non-public fields");
        }
    }
}
