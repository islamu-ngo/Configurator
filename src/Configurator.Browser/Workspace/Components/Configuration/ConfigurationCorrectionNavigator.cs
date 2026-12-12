namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;

/// <summary>Resolves a correction against the current form before the editor changes panels or requests focus.</summary>
internal static class ConfigurationCorrectionNavigator
{
    internal static WorkspaceActionableTarget? NextError(DefinitionFormModel form, string? selectedSection) =>
        form.ResolveNextErrorTarget(selectedSection) ?? form.ResolveNextActionableTarget(selectedSection);

    internal static WorkspaceActionableTarget? NextRequired(DefinitionFormModel form, string? selectedSection,
        DefinitionValidationResult? validation)
    {
        foreach (DefinitionDiagnostic diagnostic in (validation ?? form.Validate()).Diagnostics)
        {
            if (diagnostic.Code == "value-required" &&
                form.ResolveActionableTarget(diagnostic) is { CanEdit: true } candidate)
                return candidate;
        }
        return form.ResolveNextActionableTarget(selectedSection);
    }

    internal static ConfigurationCorrectionTarget? Resolve(DefinitionFormModel form, DefinitionDiagnostic diagnostic)
    {
        string fieldId = diagnostic.FieldId;
        if (fieldId.Length == 0) return ResolveRoot(form, diagnostic);

        if (!DefinitionFieldId.TryParse(fieldId, out var id)) return null;
        DefinitionValidationResult validation = form.Validate();
        if (validation.FindField(id)?.Definition is not { } field) return null;

        IReadOnlyList<string> path;
        if (diagnostic.Location is { } current)
        {
            if (!form.TryResolveCorrection(fieldId, current, out path)) return null;
        }
        else path = [fieldId, .. diagnostic.RelativePath];

        var selector = ResolveSelector(form, validation, field.Name, path);
        if (selector is not null) return selector;
        return DefinitionEditingSupport.HasPropertyRoot(form.Definition)
            ? new ConfigurationCorrectionTarget.Field(fieldId, path)
            : ResolveRoot(form, diagnostic, field.Name);
    }

    private static ConfigurationCorrectionTarget? ResolveSelector(DefinitionFormModel form,
        DefinitionValidationResult validation, string fieldName, IReadOnlyList<string> path)
    {
        // Editor coordinates start with a field ID. Both selectors use complete literal property paths.
        DefinitionOutputSelector? output = form.Definition.Presentation?.OutputSelector;
        DefinitionDeployment? deployment = validation.ConfigurationContext is null ? null : form.Definition.Deployment;
        if (output is not null || deployment is not null)
        {
            DefinitionPath correctionPath = DefinitionPath.FromSegments([fieldName, .. path.Skip(1)]);
            if (correctionPath == output?.Location)
                return new ConfigurationCorrectionTarget.Output();
            if (deployment is not null && (correctionPath == deployment.RecipePath || correctionPath == deployment.ScopePath))
                return new ConfigurationCorrectionTarget.Context();
        }

        return null;
    }

    private static ConfigurationCorrectionTarget.Root? ResolveRoot(DefinitionFormModel form,
        DefinitionDiagnostic diagnostic, string? fieldName = null)
    {
        if (diagnostic.Location is { } rootLocation)
            return form.TryResolveCorrectionPath(diagnostic.FieldId, rootLocation, out DefinitionPath literal)
                ? new ConfigurationCorrectionTarget.Root(literal) : null;
        if (fieldName is null)
            return diagnostic.RelativePath.Count == 0
                ? new ConfigurationCorrectionTarget.Root(DefinitionPath.FromSegments([])) : null;
        return new ConfigurationCorrectionTarget.Root(DefinitionPath.FromSegments([fieldName, .. diagnostic.RelativePath]));
    }
}

/// <summary>Private renderer coordinates are used only during the current navigation and never formatted for diagnostics.</summary>
internal abstract class ConfigurationCorrectionTarget
{
    private ConfigurationCorrectionTarget() { }

    internal sealed class Root(DefinitionPath location) : ConfigurationCorrectionTarget
    {
        internal DefinitionPath Location { get; } = location;
    }

    internal sealed class Field(string id, IReadOnlyList<string> path) : ConfigurationCorrectionTarget
    {
        internal string Id { get; } = id;
        internal IReadOnlyList<string> Path { get; } = path;
    }

    internal sealed class Output : ConfigurationCorrectionTarget { }
    internal sealed class Context : ConfigurationCorrectionTarget { }
}
