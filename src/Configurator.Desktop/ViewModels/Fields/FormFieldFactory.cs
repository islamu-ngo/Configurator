namespace Configurator.Desktop.ViewModels.Fields;

using Configurator.Core.Definitions;
using Configurator.Desktop.Contracts;
using Configurator.Presentation;

/// <summary>Owns one workspace's binding projections and its single shared-form refresh subscription.</summary>
internal sealed class FormFieldFactory(
    ISecretClipboardService? clipboard = null,
    ISecretGeneratorDialogService? secretGeneratorDialog = null) : IDisposable
{
    private DefinitionFormModel? _form;
    private IReadOnlyList<FieldViewModel> _fields = [];

    public IReadOnlyList<FieldViewModel> Create(DefinitionFormModel form)
    {
        ArgumentNullException.ThrowIfNull(form);
        Dispose();
        _form = form;
        if (form.Definition.Configuration is { } schema &&
            (schema.AdditionalProperties is not null || schema.Variants.Count > 0))
        {
            var root = new RootFieldViewModel(schema, PresentationStrings.Get(key: "Configure", locale: form.Locale));
            root.AttachRoot(form);
            root.Clipboard = clipboard;
            root.SecretGeneratorDialog = secretGeneratorDialog;
            _fields = Array.AsReadOnly<FieldViewModel>([root]);
        }
        else
        {
            FieldSensitivity configurationSensitivity = DefinitionSensitivityPolicy.SensitivityOf(form.Definition.Configuration);
            _fields = Array.AsReadOnly(form.Fields.Select(input =>
            {
                var field = Project(FieldProjection.TopLevel(input.Definition, configurationSensitivity));
                field.Attach(form, input);
                field.Clipboard = clipboard;
                field.SecretGeneratorDialog = secretGeneratorDialog;
                return field;
            }).ToArray());
        }
        form.InputChanged += FormChanged;
        form.ViewChanged += FormChanged;
        Refresh();
        return _fields;
    }

    public void Refresh()
    {
        if (_form is null) return;
        var validation = _form.Validate();
        foreach (var field in _fields)
            if (field is RootFieldViewModel) field.RefreshRoot();
            else field.Refresh(validation);
    }

    private void FormChanged(object? sender, EventArgs args) => Refresh();

    public void Dispose()
    {
        if (_form is not null)
        {
            _form.InputChanged -= FormChanged;
            _form.ViewChanged -= FormChanged;
        }
        foreach (var field in _fields) field.Dispose();
        _fields = [];
        _form = null;
        GC.SuppressFinalize(this);
    }

    internal static FieldViewModel Project(FieldProjection projection)
    {
        DefinitionNode schema = projection.Schema;
        return schema.Secret is null && schema.Keywords.TryGetProperty("enum", out _)
            ? new EnumFieldViewModel(projection)
            : schema.Type switch
            {
                DefinitionNodeType.Text => new StringFieldViewModel(projection),
                DefinitionNodeType.WholeNumber or DefinitionNodeType.Number => new NumericFieldViewModel(projection),
                DefinitionNodeType.Boolean => new BooleanFieldViewModel(projection),
                DefinitionNodeType.Mapping when schema.Variants.Count > 0 => new VariantFieldViewModel(projection),
                DefinitionNodeType.Mapping when schema.AdditionalProperties is not null => new MapFieldViewModel(projection),
                DefinitionNodeType.Mapping => new ObjectFieldViewModel(projection),
                DefinitionNodeType.Sequence => new ListFieldViewModel(projection),
                _ => throw new InvalidOperationException("Unknown admitted field type.")
            };
    }
}
