namespace Configurator.Browser.Components.Common;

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
        bool Changed<T>(string name, T current) =>
            parameters.TryGetValue<T>(name, out var supplied) && !EqualityComparer<T>.Default.Equals(x: current, y: supplied);

        bool attributesChanged = parameters.TryGetValue(nameof(UserAttributes), out Dictionary<string, object>? attributes)
            && ((UserAttributes?.Count ?? 0) != (attributes?.Count ?? 0)
                || attributes?.Any(item => UserAttributes is null
                    || !UserAttributes.TryGetValue(item.Key, out object? current) || !Equals(objA: current, objB: item.Value)) == true);
        _suppressParameterRender = !(attributesChanged
            || parameters.TryGetValue<DefinitionNode>(nameof(ChoiceSchema), out var schema) && !ReferenceEquals(objA: ChoiceSchema, objB: schema)
            || Changed(nameof(NamingMode), NamingMode)
            || Changed(name: nameof(Locale), current: Locale)
            || Changed(name: nameof(Value), current: Value)
            || Changed(name: nameof(InputId), current: InputId)
            || Changed(nameof(Disabled), Disabled)
            || Changed(nameof(Required), Required)
            || Changed(nameof(Error), Error)
            || Changed(name: nameof(ErrorId), current: ErrorId)
            || Changed(name: nameof(HelperId), current: HelperId)
            || Changed(name: nameof(ErrorText), current: ErrorText)
            || Changed(nameof(Variant), Variant)
            || Changed(nameof(Margin), Margin));
        try
        {
            return base.SetParametersAsync(parameters);
        }
        finally
        {
            _suppressParameterRender = false;
        }
    }

    protected override bool ShouldRender() => !_suppressParameterRender && base.ShouldRender();
}
