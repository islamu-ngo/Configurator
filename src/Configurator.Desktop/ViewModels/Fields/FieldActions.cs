namespace Configurator.Desktop.ViewModels.Fields;

using Configurator.Core.Definitions;

/// <summary>Routes editing commands through the current editor path, even after a list reorder.</summary>
internal sealed class FieldActions(FieldViewModel field)
{
    internal void Reset()
    {
        if (field.IsDisposed) return;
        field.Form.ResetValue(field.EditorPath);
        field.RequestFocus();
    }

    internal void SetNull()
    {
        if (field.IsDisposed) return;
        field.Form.SetNull(field.EditorPath);
        field.RequestFocus();
    }

    internal void Remove()
    {
        if (field.Parent is ListFieldViewModel list) list.RemoveItemCommand.Execute(field);
        else if (field.Parent is MapFieldViewModel map) map.RemoveEntryCommand.Execute(field);
    }

    internal void Clear()
    {
        if (field.IsDisposed || !field.CanClear) return;
        if (field.IsListItem && field.Schema.Type == DefinitionNodeType.Text)
            field.Form.EditValue(field.EditorPath, "");
        else field.Form.SetValue(field.EditorPath, null);
        field.RequestFocus();
    }

    internal void ApplySuggestion()
    {
        if (field.IsDisposed || !field.HasSuggestion) return;
        if (field.Schema.PresentationMetadata.SuggestedSource is not null)
            field.RootEditor.SuggestionReviewRequested?.Invoke(field.EditorPath);
        else
        {
            field.Form.ApplySuggestion(field.EditorPath);
            field.RequestFocus();
        }
    }

    internal void Supply()
    {
        if (field.IsDisposed || !field.CanEdit) return;
        bool supplied = field.Schema.Type == DefinitionNodeType.Mapping ? field.Form.SupplyObject(field.EditorPath) : field.Form.SupplyList(field.EditorPath);
        if (supplied) field.RequestFocus();
    }
}
