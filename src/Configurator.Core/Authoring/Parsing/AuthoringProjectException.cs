namespace Configurator.Core.Definitions.Authoring;

using Configurator.Core.Composition;

/// <summary>Reports a refused project without retaining source content or native paths.</summary>
public sealed class AuthoringProjectException : Exception
{
    public AuthoringProjectException() : this("Authoring project refused.") { }
    private AuthoringProjectException(string message) : this(message, null) { }
    private AuthoringProjectException(string message, Exception? innerException) : base(message, innerException) { }

    public AuthoringProjectException(CompositionFailureCode code, DefinitionSourceSpan? span = null) : this()
    {
        Code = code;
        Span = span;
    }

    public CompositionFailureCode Code { get; } = CompositionFailureCode.InvalidDocument;
    public DefinitionSourceSpan? Span { get; }
}
