namespace Configurator.Cli.IO;


internal sealed class DefinitionFileException : Exception
{
    internal DefinitionFileException() : this("definition-source-invalid") { }
    internal DefinitionFileException(string code) : this(code, null) { }
    private DefinitionFileException(string code, Exception? innerException) : base(code, innerException) => Code = code;
    internal string Code { get; }
}

