using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Configurator.CodeStyle.Analyzers;

internal static class PositionalRecordReadability
{
    internal static void Analyze(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is RecordDeclarationSyntax { ParameterList: { } list } record &&
            !record.ContainsDiagnostics && IsComplex(context, list))
        {
            context.ReportDiagnostic(Diagnostic.Create(ReadabilityDiagnostics.PositionalRecord, record.Identifier.GetLocation()));
        }
    }

    private static bool IsComplex(SyntaxNodeAnalysisContext context, ParameterListSyntax list)
    {
        if (list.Parameters.Count >= 5)
        {
            return true;
        }

        var booleans = 0;
        var optionalRun = 0;
        foreach (var syntax in list.Parameters)
        {
            if (context.SemanticModel.GetDeclaredSymbol(syntax, context.CancellationToken) is not IParameterSymbol parameter)
            {
                optionalRun = 0;
                continue;
            }

            var (type, nullable) = parameter.Type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                ? (named.TypeArguments[0], true)
                : (parameter.Type, parameter.NullableAnnotation == NullableAnnotation.Annotated);

            if (type.SpecialType == SpecialType.System_Boolean && ++booleans >= 3)
            {
                return true;
            }

            optionalRun = IsPrimitive(type.SpecialType) && (nullable || parameter.IsOptional) ? optionalRun + 1 : 0;
            if (optionalRun >= 3)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPrimitive(SpecialType type) => type is
        SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
        SpecialType.System_IntPtr or SpecialType.System_UIntPtr or
        SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;
}
