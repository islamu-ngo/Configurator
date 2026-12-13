namespace Configurator.Core.Definitions.Authoring;

public sealed class DefinitionSchemaImportException : Exception
{
    public DefinitionSchemaImportException() : this("schema-document-invalid") { }
    internal DefinitionSchemaImportException(string code) : this(code, innerException: null) { }
    private DefinitionSchemaImportException(string code, Exception? innerException) : base(code, innerException) => Code = code;

    internal DefinitionSchemaImportException(string code, IEnumerable<DefinitionSchemaTransformation> transformations)
        : this(code) => Transformations = Array.AsReadOnly(transformations.ToArray());

    public string Code { get; }
    public IReadOnlyList<DefinitionSchemaTransformation> Transformations { get; } = [];
}
