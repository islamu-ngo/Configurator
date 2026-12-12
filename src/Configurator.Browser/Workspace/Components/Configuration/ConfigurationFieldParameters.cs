namespace Configurator.Browser.Components.Configuration;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;

/// <summary>Compares incoming values before Blazor applies them. Parameter views never outlive the call.</summary>
internal sealed class ConfigurationFieldParameters
{
    private DefinitionFormModel? _form;
    private DefinitionFormProjection? _projection;
    private long _revision = -1;
    private string? _locale;

    internal void Remember(DefinitionFormModel form)
    {
        _form = form;
        _revision = form.InputRevision;
        _projection = form.Projection;
        _locale = form.Locale;
    }

    private bool Matches(DefinitionFormModel form) =>
        ReferenceEquals(objA: _form, objB: form) && _revision == form.InputRevision &&
        _locale == form.Locale && ReferenceEquals(objA: _projection, objB: form.Projection);

    internal bool Unchanged(ParameterView parameters, DefinitionFormModel form, ConfigurationField field) =>
        Matches(form) &&
        !Changed(parameters, nameof(field.MountNode), field.MountNode) &&
        !Changed(parameters, nameof(field.MountRevision), field.MountRevision) &&
        SameBinding(parameters, field.Schema, field.Path) &&
        !Changed(parameters, nameof(field.LiteralPath), field.LiteralPath) &&
        !Changed(parameters, nameof(field.Validation), field.Validation) &&
        !Changed(parameters, nameof(field.ValidationChanged), field.ValidationChanged) &&
        !Changed(parameters, nameof(field.RequestSecretConsent), field.RequestSecretConsent) &&
        SameDisplay(parameters, field);

    internal bool Unchanged(ParameterView parameters, DefinitionFormModel form, ConfigurationSettingRow row) =>
        Matches(form) &&
        !Changed(parameters, name: nameof(row.Identity), current: row.Identity) &&
        SameBinding(parameters, row.Schema, row.Path) &&
        !Changed(parameters, nameof(row.Location), row.Location) &&
        SameDisplay(parameters, row);

    private static bool SameBinding(ParameterView parameters, DefinitionNode schema, IReadOnlyList<string> path) =>
        !(parameters.TryGetValue<DefinitionNode>(nameof(ConfigurationField.Schema), out var supplied) &&
            !ReferenceEquals(objA: schema, objB: supplied)) &&
        !PathChanged(parameters, nameof(ConfigurationField.Path), path);

    private static bool SameDisplay(ParameterView parameters, ConfigurationField field) =>
        !Changed(parameters, nameof(field.InheritedSecret), field.InheritedSecret) &&
        !Changed(parameters, nameof(field.RequiredOverride), field.RequiredOverride) &&
        !Changed(parameters, name: nameof(field.TitleOverride), current: field.TitleOverride) &&
        !Changed(parameters, nameof(field.FocusFirstControl), field.FocusFirstControl) &&
        !Changed(parameters, nameof(field.FocusGeneration), field.FocusGeneration) &&
        !Changed(parameters, nameof(field.FocusRow), field.FocusRow) &&
        !PathChanged(parameters, nameof(field.FocusPath), field.FocusPath) &&
        !Changed(parameters, nameof(field.SectionAllRequired), field.SectionAllRequired);

    private static bool SameDisplay(ParameterView parameters, ConfigurationSettingRow row) =>
        !Changed(parameters, nameof(row.Validation), row.Validation) &&
        !Changed(parameters, nameof(row.RequiredOverride), row.RequiredOverride) &&
        !Changed(parameters, nameof(row.SectionAllRequired), row.SectionAllRequired) &&
        !Changed(parameters, nameof(row.InheritedSecret), row.InheritedSecret) &&
        !Changed(parameters, name: nameof(row.TitleOverride), current: row.TitleOverride) &&
        !Changed(parameters, nameof(row.FocusFirstControl), row.FocusFirstControl) &&
        !Changed(parameters, nameof(row.FocusGeneration), row.FocusGeneration) &&
        !PathChanged(parameters, nameof(row.FocusPath), row.FocusPath);

    private static bool Changed<T>(ParameterView parameters, string name, T current) =>
        parameters.TryGetValue<T>(name, out var supplied) && !EqualityComparer<T>.Default.Equals(x: current, y: supplied);

    private static bool PathChanged(ParameterView parameters, string name, IReadOnlyList<string> current) =>
        parameters.TryGetValue<IReadOnlyList<string>>(name, out var supplied) && !current.SequenceEqual(supplied);
}
