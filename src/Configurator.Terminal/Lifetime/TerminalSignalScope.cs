namespace Configurator.Terminal.Lifetime;

using System.Runtime.InteropServices;
using Configurator.Terminal.Buffers;

internal sealed class TerminalSignalScope : IDisposable
{
    private readonly List<PosixSignalRegistration> _registrations = [];
    private readonly TerminalSecretBuffer _secret;
    private Action? _stop;
    private int _disposed;
    private int _requested;

    internal TerminalSignalScope(TerminalSecretBuffer secret, Action stop)
    {
        _secret = secret ?? throw new ArgumentNullException(nameof(secret));
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        Console.CancelKeyPress += OnCancelKeyPress;
        if (!OperatingSystem.IsWindows())
        {
            Register(PosixSignal.SIGTERM);
            Register(PosixSignal.SIGHUP);
            Register(PosixSignal.SIGQUIT);
            Register(PosixSignal.SIGTSTP);
        }
    }

    private void Register(PosixSignal signal)
    {
        try
        {
            _registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                RequestStop();
            }));
        }
        catch (PlatformNotSupportedException)
        {
        }
        catch (ArgumentException)
        {
        }
    }

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        RequestStop();
    }

    internal void RequestStop()
    {
        _secret.Clear();
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _requested, 1) != 0) return;
        try
        {
            Volatile.Read(ref _stop)?.Invoke();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            // Containment reason: Keep a terminal lifecycle failure from escaping onto the OS signal callback after clearing the secret buffer. The request latch does not prove a close was queued.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _stop, null);
        Console.CancelKeyPress -= OnCancelKeyPress;
        foreach (PosixSignalRegistration registration in _registrations)
            registration.Dispose();
        _registrations.Clear();
        _secret.Clear();
    }
}
