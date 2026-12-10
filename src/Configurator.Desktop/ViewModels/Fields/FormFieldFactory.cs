namespace Configurator.Desktop.ViewModels.Fields;

using Configurator.Core.Definitions;
using Configurator.Desktop.Services;
using Configurator.Presentation;

/// <summary>Owns one workspace's binding projections and its single shared-form refresh subscription.</summary>
public sealed class FormFieldFactory(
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
            bool configurationProtected = DefinitionSensitivityPolicy.SensitivityOf(form.Definition.Configuration) != FieldSensitivity.Public;
            _fields = Array.AsReadOnly(form.Fields.Select(input =>
            {
                var field = Project(input.Definition.Node, input.Definition.Name, input.Definition.Required,
                    null, listItem: false, configurationProtected);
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
        var roots = validation.Fields.ToDictionary(state => state.Id, StringComparer.Ordinal);
        foreach (var field in _fields)
            if (field is RootFieldViewModel) field.RefreshRoot();
            else field.Refresh(roots[field.Id]);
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

    internal static FieldViewModel Project(DefinitionNode schema, string name, bool required,
        FieldViewModel? parent, bool listItem, bool inheritedMasking = false) =>
        schema.Secret is null && schema.Keywords.TryGetProperty("enum", out _)
            ? new EnumFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking)
            : schema.Type switch
            {
                DefinitionNodeType.Text => new StringFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.WholeNumber or DefinitionNodeType.Number =>
                    new NumericFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.Boolean => new BooleanFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.Mapping when schema.Variants.Count > 0 =>
                    new VariantFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.Mapping when schema.AdditionalProperties is not null =>
                    new MapFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.Mapping => new ObjectFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                DefinitionNodeType.Sequence => new ListFieldViewModel(schema, name, required, parent, listItem: listItem, inheritedMasking: inheritedMasking),
                _ => throw new InvalidOperationException("Unknown admitted field type.")
            };
}
