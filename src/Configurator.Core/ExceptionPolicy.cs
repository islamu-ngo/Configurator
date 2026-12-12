namespace Configurator.Core;

/// <summary>Excludes runtime failures where a client cannot safely promise recovery or publish a result.</summary>
public static class ExceptionPolicy
{
    public static bool IsRecoverable(Exception exception) =>
        exception is not (null or AccessViolationException or StackOverflowException or OutOfMemoryException);
}
