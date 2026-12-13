namespace Configurator.Browser.Components.Primitives;

using Configurator.Core.Definitions;
using Configurator.Presentation;
using Microsoft.AspNetCore.Components;
using MudBlazor;

/// <summary>
/// Refreshes choice callbacks on every parameter update while avoiding unchanged
/// field output. Internal popup and keyboard events retain their own renders.
/// </summary>
public sealed class AppSelectField : MudSelect<string>
{
    [Parameter] public DefinitionNode ChoiceSchema { get; set; } = null!;
    [Parameter] public WorkspaceNamingMode NamingMode { get; set; }
    [Parameter] public string Locale { get; set; } = "en";
    private bool _suppressParameterRender;

    public override Task SetParametersAsync(ParameterView parameters)
    {
        _suppressParameterRender = !AttributesChanged(parameters) && !ChoiceChanged(parameters) && !AppearanceChanged(parameters);
        try
        {
            return base.SetParametersAsync(parameters);
        }
        finally
        {
            _suppressParameterRender = false;
        }
    }

    private bool AttributesChanged(ParameterView parameters) =>
        parameters.TryGetValue(nameof(UserAttributes), out Dictionary<string, object>? attributes)
        && ((UserAttributes?.Count ?? 0) != (attributes?.Count ?? 0)
            || attributes?.Any(item => UserAttributes is null
                || !UserAttributes.TryGetValue(item.Key, out object? current) || !Equals(objA: current, objB: item.Value)) == true);

    private bool ChoiceChanged(ParameterView parameters) =>
        parameters.TryGetValue<DefinitionNode>(nameof(ChoiceSchema), out var schema) && !ReferenceEquals(objA: ChoiceSchema, objB: schema)
        || Changed(parameters, nameof(NamingMode), NamingMode)
        || Changed(parameters, name: nameof(Locale), current: Locale)
        || Changed(parameters, name: nameof(Value), current: Value)
        || Changed(parameters, name: nameof(InputId), current: InputId)
        || Changed(parameters, nameof(Disabled), Disabled)
        || Changed(parameters, nameof(Required), Required);

    private bool AppearanceChanged(ParameterView parameters) =>
        Changed(parameters, nameof(Error), Error)
        || Changed(parameters, name: nameof(ErrorId), current: ErrorId)
        || Changed(parameters, name: nameof(HelperId), current: HelperId)
        || Changed(parameters, name: nameof(ErrorText), current: ErrorText)
        || Changed(parameters, nameof(Variant), Variant)
        || Changed(parameters, nameof(Margin), Margin);

    private static bool Changed<T>(ParameterView parameters, string name, T current) =>
        parameters.TryGetValue<T>(name, out var supplied) && !EqualityComparer<T>.Default.Equals(x: current, y: supplied);

    protected override bool ShouldRender() => !_suppressParameterRender && base.ShouldRender();
}
