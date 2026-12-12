namespace Configurator.Presentation;

using System.Text.Json;
using Configurator.Core.Definitions;

internal readonly struct DefinitionEditorLabel(string display, string wireToken, WorkspaceNamingMode namingMode,
    bool canCopy)
{
    internal string Display { get; } = display;
    internal string WireToken { get; } = wireToken;
    internal WorkspaceNamingMode NamingMode { get; } = namingMode;
    internal bool CanCopy { get; } = canCopy;
    internal string Active => NamingMode == WorkspaceNamingMode.Technical && WireToken.Length > 0 ? WireToken : Display;
    internal string Secondary => NamingMode == WorkspaceNamingMode.Technical ? Display : WireToken;
}

internal readonly record struct DefinitionDeprecation(bool Declared, string? Guidance)
{
    internal bool IsDeprecated => Declared || Guidance is not null;
}

internal readonly struct DefinitionEditorGuidance
{
    internal required string? Description { get; init; }
    internal required string? Instructions { get; init; }
    internal required string? Units { get; init; }
    internal required string? Placeholder { get; init; }
    internal required string? DefaultText { get; init; }
    internal required string? IfOmittedDisplay { get; init; }
    internal required DefinitionDeprecation Deprecation { get; init; }
    internal required IReadOnlyList<DefinitionGuidanceLink> Links { get; init; }
}

public sealed record DefinitionBooleanLabels(string TrueLabel, string FalseLabel);

public sealed class DefinitionChoicePresentation
{
    internal DefinitionChoicePresentation(JsonElement value, DefinitionEditorLabel label,
        string? explanation, DefinitionDeprecation deprecation = default)
    {
        Value = value.Clone();
        Label = label.Active;
        Explanation = explanation;
        DisplayLabel = label.Display;
        WireToken = label.WireToken;
        IsDeprecated = deprecation.IsDeprecated;
        DeprecationGuidance = deprecation.Guidance;
        HasCopyableWireToken = label.CanCopy;
    }

    public JsonElement Value { get; }
    public string Label { get; }
    public string? Explanation { get; }
    public string DisplayLabel { get; }
    public string WireToken { get; }
    public bool IsDeprecated { get; }
    public string? DeprecationGuidance { get; }
    public bool HasCopyableWireToken { get; }
}

/// <summary>Public display metadata over the original admitted typed schema; no answer values are retained.</summary>
public sealed class DefinitionEditorPresentation
{
    internal DefinitionEditorPresentation(DefinitionNode schema, DefinitionEditorLabel label, bool hasExplicitTitle,
        DefinitionEditorGuidance guidance, IReadOnlyList<DefinitionChoicePresentation> choices,
        DefinitionBooleanLabels booleanLabels, (int Fields, int Sections, string? Summary) controller)
    {
        Schema = schema;
        Title = label.Active;
        Description = guidance.Description;
        Instructions = guidance.Instructions;
        Units = guidance.Units;
        Choices = choices;
        Links = guidance.Links;
        NamingMode = label.NamingMode;
        DisplayLabel = label.Display;
        WireToken = label.WireToken;
        SecondaryLabel = label.Secondary;
        HasExplicitTitle = hasExplicitTitle;
        HasCopyableWireToken = label.CanCopy;
        Placeholder = guidance.Placeholder;
        DefaultText = guidance.DefaultText;
        IfOmittedDisplay = guidance.IfOmittedDisplay;
        IsDeprecated = guidance.Deprecation.IsDeprecated;
        DeprecationGuidance = guidance.Deprecation.Guidance;
        Widget = schema.PresentationMetadata.Widget;
        Rows = schema.PresentationMetadata.Rows;
        Syntax = schema.PresentationMetadata.Syntax;
        BooleanLabels = booleanLabels;
        ItemTitlePath = schema.PresentationMetadata.ItemTitlePath;
        UniqueBy = schema.UniqueBy;
        OrderedPropertyNames = schema.OrderedPropertyNames;
        ControlledFieldCount = controller.Fields;
        ControlledSectionCount = controller.Sections;
        ControllerImpactSummary = controller.Summary;
    }

    public DefinitionNode Schema { get; }
    public string Title { get; }
    public string? Description { get; }
    public string? Instructions { get; }
    public string? Units { get; }
    public IReadOnlyList<DefinitionChoicePresentation> Choices { get; }
    public IReadOnlyList<DefinitionGuidanceLink> Links { get; }
    public WorkspaceNamingMode NamingMode { get; }
    public string DisplayLabel { get; }
    public string WireToken { get; }
    public string SecondaryLabel { get; }
    public bool HasExplicitTitle { get; }
    public bool HasCopyableWireToken { get; }
    public string? Placeholder { get; }
    public string? DefaultText { get; }
    public string? IfOmittedDisplay { get; }
    public bool IsDeprecated { get; }
    public string? DeprecationGuidance { get; }
    public DefinitionFieldWidget Widget { get; }
    public int? Rows { get; }
    public string? Syntax { get; }
    public DefinitionBooleanLabels BooleanLabels { get; }
    public DefinitionPath? ItemTitlePath { get; }
    public IReadOnlyList<DefinitionPath> UniqueBy { get; }
    public IReadOnlyList<string> OrderedPropertyNames { get; }
    public int ControlledFieldCount { get; }
    public int ControlledSectionCount { get; }
    public bool IsController => ControlledFieldCount > 0;
    public string? ControllerImpactSummary { get; }

    /// <summary>Builds localized false/true choice metadata for boolean editors without altering enum Choices.</summary>
    public IReadOnlyList<DefinitionChoicePresentation> GetBooleanChoicePresentations()
    {
        if (Schema.Type != DefinitionNodeType.Boolean) return [];
        return Array.AsReadOnly(new DefinitionChoicePresentation[]
        {
            new(JsonSerializer.SerializeToElement(value: false),
                new(display: BooleanLabels.FalseLabel, wireToken: "false", NamingMode, HasCopyableWireToken), null),
            new(JsonSerializer.SerializeToElement(value: true),
                new(display: BooleanLabels.TrueLabel, wireToken: "true", NamingMode, HasCopyableWireToken), null)
        });
    }
}
