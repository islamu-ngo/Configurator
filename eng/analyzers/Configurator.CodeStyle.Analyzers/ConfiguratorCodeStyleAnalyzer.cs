using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Configurator.CodeStyle.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfiguratorCodeStyleAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ReadabilityDiagnostics.All;

    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new ArgumentNullException(nameof(context));
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var expressionTree = start.Compilation.GetTypeByMetadataName("System.Linq.Expressions.Expression`1");
            start.RegisterOperationAction(call => CallReadability.Analyze(call, expressionTree),
                OperationKind.Invocation, OperationKind.ObjectCreation);
        });
        context.RegisterSyntaxNodeAction(PositionalRecordReadability.Analyze,
            SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration);
    }
}
