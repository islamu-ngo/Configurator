namespace Configurator.Presentation.Queries;

using System.Text.Json;
using Configurator.Core.Definitions;

/// <summary>Resolves display facts without access to the editor, its lifetime or any mutable field.</summary>
internal static class DefinitionEditorQueries
{
    internal static DefinitionAnswerOrigin RootOrigin(DefinitionValidationResult validation, DefinitionPath path,
        bool hasSuppliedValue, DefinitionAnswerOrigin origin)
    {
        if (!validation.TryGetEffectiveValue(path, out _)) return DefinitionAnswerOrigin.Omitted;
        return hasSuppliedValue && origin != DefinitionAnswerOrigin.Omitted ? origin : DefinitionAnswerOrigin.Defaulted;
    }

    internal static JsonElement? EffectiveValue(DefinitionValidationResult validation, DefinitionPath path) =>
        validation.TryGetEffectiveValue(path, out JsonElement value) ? value : null;

    internal static (IReadOnlyList<string> ArtifactIds, IReadOnlyList<string> BindingKeys) Bindings(
        DefinitionOutputReachIndex reach, DefinitionPath path)
    {
        var binding = reach.GetBindings(path);
        return (binding.ArtifactIds, binding.BindingKeys);
    }
}
