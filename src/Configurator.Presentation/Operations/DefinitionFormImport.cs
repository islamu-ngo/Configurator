namespace Configurator.Presentation;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Core.Definitions;

/// <summary>Limits byte custody to the read, assessment and generation-checked adoption of a single artifact.</summary>
internal static class DefinitionFormImport
{
    internal static async Task<DefinitionImportResult> ConsumeAsync(PreparationDefinition definition, string artifactId,
        AnswerSnapshot original, IReadOnlySet<DefinitionFieldId> replaceableDefaults,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>>> read, Func<DefinitionImportResult, DefinitionImportResult> adopt,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        ReadOnlyMemory<byte> bytes;
        try { bytes = await read(cancellationToken).ConfigureAwait(continueOnCapturedContext: true); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Cancelled();
        }
        try
        {
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            DefinitionImportResult result = DefinitionImport.Assess(definition, artifactId, bytes, original, replaceableDefaults);
            return result.Succeeded ? adopt(result) : result;
        }
        finally
        {
            if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> buffer))
                CryptographicOperations.ZeroMemory(buffer.AsSpan());
        }
    }

    internal static DefinitionImportResult? FindConflict(DefinitionImportResult result, DefinitionEditingState editing,
        Func<DefinitionPath, bool> profileBlocks)
    {
        if (result.Answers!.Values.Keys.Any(name => profileBlocks(DefinitionPath.FromSegments([name]))) ||
            result.Answers.Omitted.Any(profileBlocks))
            return new(Succeeded: false, null, "profile-replacement-required");
        if (editing.RootInput.InvalidPaths.Count > 0) return DraftConflict("");
        DefinitionFieldInput? pending = editing.Fields.FirstOrDefault(field =>
            result.ProvidedFields.Contains(field.Definition.Id) && field.InputDiagnosticCode is not null);
        return pending is null ? null : DraftConflict(pending.Definition.Id.ToString());
    }

    private static DefinitionImportResult Cancelled() => new(Succeeded: false, null, "import-cancelled");

    private static DefinitionImportResult DraftConflict(string fieldId) =>
        new(Succeeded: false, null, "answer-conflict") { Diagnostic = new(Code: "answer-conflict", FieldId: fieldId) };
}
