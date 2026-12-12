namespace Configurator.Browser.Models;

public sealed class BrowserLaunchException : Exception
{
    private BrowserLaunchException() : this("source-invalid") { }
    public BrowserLaunchException(string code) : this(code, innerException: null) { }
    private BrowserLaunchException(string code, Exception? innerException) : base(code, innerException) => Code = code;

    public string Code { get; }
}
