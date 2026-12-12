namespace Configurator.Desktop.ViewModels.Fields;

using Configurator.Core.Definitions;

/// <summary>Places the existing native editor at the literal workspace root without introducing an answer property.</summary>
internal sealed class RootFieldViewModel : FieldViewModel
{
    internal RootFieldViewModel(DefinitionNode schema, string title)
        : base(FieldProjection.Root(schema, title))
    {
        Editor = FormFieldFactory.Project(FieldProjection.RootEditor(this, schema));
    }

    public FieldViewModel Editor { get; }
    internal override IEnumerable<FieldViewModel> Descendants => [Editor];
}
