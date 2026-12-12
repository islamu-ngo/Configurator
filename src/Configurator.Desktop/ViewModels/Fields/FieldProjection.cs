namespace Configurator.Desktop.ViewModels.Fields;

using Configurator.Core.Definitions;

/// <summary>Describes a field's location before an editor is attached to the shared form.</summary>
internal readonly struct FieldProjection
{
    private FieldProjection(DefinitionNode schema, string name, FieldViewModel? parent, bool required,
        FieldSensitivity enclosingSensitivity = FieldSensitivity.Public)
    {
        Schema = schema;
        Name = name;
        Parent = parent;
        IsRequired = required;
        EnclosingSensitivity = enclosingSensitivity;
    }

    internal DefinitionNode Schema { get; }
    internal string Name { get; }
    internal FieldViewModel? Parent { get; }
    internal bool IsRequired { get; }
    internal bool IsListItem => Parent is ListFieldViewModel;

    // Configuration and selected branch nodes have no separate editor to propagate their sensitivity.
    internal FieldSensitivity EnclosingSensitivity { get; }

    internal static FieldProjection Root(DefinitionNode schema, string title) =>
        new(schema, title, null, required: true);

    internal static FieldProjection RootEditor(RootFieldViewModel root, DefinitionNode schema) =>
        new(schema, string.Empty, root, required: true);

    internal static FieldProjection TopLevel(FieldDefinition field, FieldSensitivity configurationSensitivity) =>
        new(field.Node, field.Name, null, field.Required, configurationSensitivity);

    internal static FieldProjection Property(FieldViewModel parent, DefinitionNode container, string name) =>
        new(container.Properties[name], name, parent, container.Required.Contains(name, StringComparer.Ordinal),
            parent is VariantFieldViewModel ? DefinitionSensitivityPolicy.SensitivityOf(container) : FieldSensitivity.Public);

    internal static FieldProjection ListItem(ListFieldViewModel parent, DefinitionNode schema) =>
        new(schema, "item", parent, required: true);

    internal static FieldProjection MapEntry(MapFieldViewModel parent, DefinitionNode schema, string key) =>
        new(schema, key, parent, required: false);
}
