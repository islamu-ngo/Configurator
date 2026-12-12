namespace Configurator.Core.Composition;

public sealed class CompositionException : Exception
{
    public CompositionException() : this("Setup composition failed.") { }
    private CompositionException(string message) : this(message, null) { }
    private CompositionException(string message, Exception? innerException) : base(message, innerException) { }

    internal CompositionException(CompositionFailureCode code, CompositionSourceLocation? location = null)
        : this()
    {
        Code = code;
        Location = location;
    }

    public CompositionFailureCode Code { get; } = CompositionFailureCode.InvalidSource;
    internal CompositionSourceLocation? Location { get; }
}
