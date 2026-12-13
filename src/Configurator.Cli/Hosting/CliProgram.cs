using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Configurator.Artifacts;
using Configurator.Core;
using Configurator.Core.Artifacts;
using Microsoft.Win32.SafeHandles;

namespace Configurator.Cli.Hosting;

internal static class CliProgram
{
    internal static async Task<int> RunAsync(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, context) =>
        {
            context.Cancel = true;
            cancellation.Cancel();
        };
        // Unix Console signal registration initializes the terminal and emits keypad controls.
        if (OperatingSystem.IsWindows()) Console.CancelKeyPress += cancel;
        try
        {
            using PosixSignalRegistration? interrupt = OperatingSystem.IsWindows() ? null
                : PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
                {
                    context.Cancel = true;
                    cancellation.Cancel();
                });
            using PosixSignalRegistration? termination = OperatingSystem.IsWindows() ? null
                : PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
                {
                    context.Cancel = true;
                    cancellation.Cancel();
                });
            return await RunInvocationAsync(args, cancellation.Token).ConfigureAwait(continueOnCapturedContext: false);
        }
        catch (ArgumentException)
        {
            return (int)CliExitCode.Usage;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Containment reason: Return the I/O exit code if startup cannot open or use the process streams.
            return (int)CliExitCode.Io;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            // Containment reason: Keep unexpected startup faults from reaching the process console as raw exceptions.
            return (int)CliExitCode.Internal;
        }
        finally { if (OperatingSystem.IsWindows()) Console.CancelKeyPress -= cancel; }
    }

    private static async Task<int> RunInvocationAsync(string[] args, CancellationToken cancellationToken)
    {
        CliMode mode = CliArgumentPreflight.Mode(args);
        // Non-owning handles can hang async pipe disposal after cancellation.
        using SafePipeHandle? inputHandle = OperatingSystem.IsWindows() ? null : new((IntPtr)0, ownsHandle: true);
        using SafePipeHandle? outputHandle = OperatingSystem.IsWindows() ? null : new((IntPtr)1, ownsHandle: true);
        using SafePipeHandle? errorHandle = OperatingSystem.IsWindows() ? null : new((IntPtr)2, ownsHandle: true);
        using SafeFileHandle? outputFileHandle = OperatingSystem.IsWindows() ? null : new((IntPtr)1, ownsHandle: false);
        using SafeFileHandle? errorFileHandle = OperatingSystem.IsWindows() ? null : new((IntPtr)2, ownsHandle: false);
        using Stream standardOutput = OpenStandardStream(1, outputHandle, outputFileHandle);
        using Stream standardError = OpenStandardStream(2, errorHandle, errorFileHandle);
        var writer = new SystemWriter(standardOutput);
        var error = new SystemWriter(standardError);
        var io = new CliIo(new SystemInput(inputHandle), output: writer, error: error, new PublicDefinitionFiles(), maximumOutputBytes: 65_536, maximumBytes: 4 * 1024 * 1024);
        CliInvocation invocation;
        try
        {
            invocation = new(args, mode, io);
        }
        catch (ArgumentException)
        {
            return (int)await new CliApplication().RejectArgumentsAsync(mode, io, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        }
        return (int)await new CliApplication().RunAsync(invocation, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static Stream OpenStandardStream(int descriptor, SafePipeHandle? handle, SafeFileHandle? fileHandle = null)
    {
        if (handle is not null)
        {
            try
            {
                return new NamedPipeClientStream(descriptor == 0 ? PipeDirection.In : PipeDirection.Out,
                isAsync: true, isConnected: true, handle);
            }
            catch (IOException)
            {
                // Console output streams also initialize the terminal driver on their first write.
                if (fileHandle is not null) return new FileStream(fileHandle, FileAccess.Write,
                    1, isAsync: false);
            }
        }
        return descriptor switch
        {
            0 => Console.OpenStandardInput(),
            1 => Console.OpenStandardOutput(),
            _ => Console.OpenStandardError()
        };
    }

    private sealed class SystemInput(SafePipeHandle? standardInput) : ICliInput
    {
        public async ValueTask<CliInputBuffer> ReadAsync(string path, int maximumBytes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (maximumBytes is < 1 or > 4 * 1024 * 1024) throw new IOException("input-bound");
            if (path == "-" && !Console.IsInputRedirected) throw new IOException("stdin-redirect-required");
            byte[] bytes = new byte[maximumBytes + 1];
            try
            {
                Stream stream = path == "-"
                    ? OpenStandardStream(0, standardInput)
                    : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using var lifetime = stream.ConfigureAwait(continueOnCapturedContext: false);
                int total = 0;
                while (true)
                {
                    int read = await stream.ReadAsync(bytes.AsMemory(start: total, length: Math.Min(val1: 8192, val2: bytes.Length - total)), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (read == 0) return new CliInputBuffer(bytes, total);
                    total += read;
                    if (total > maximumBytes) throw new IOException("input-bound");
                }
            }
            catch
            {
                // Containment reason: Wipe the partial input buffer before propagating a failed read, size check, or cancellation.
                CryptographicOperations.ZeroMemory(bytes);
                throw;
            }
        }
    }

    internal sealed class SystemWriter(Stream standardOutput, IProtectedArtifactWriter? protectedWriter = null) : ICliWriter
    {
        private readonly IProtectedArtifactWriter _protectedWriter = protectedWriter ?? new ProtectedArtifactWriter();

        public async ValueTask<ProtectedArtifactStatus?> CheckArtifactDestinationAsync(string path, CancellationToken cancellationToken)
        {
            // Exercise protected admission with inert bytes, then discard the unpublished preparation.
            using ProtectedArtifactPreparation preparation = await _protectedWriter.PrepareAsync(
                ArtifactKind.Configuration, path, new byte[] { 0 }, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return preparation.RejectionStatus;
        }

        public async ValueTask WriteAsync(string path, ReadOnlyMemory<byte> bytes, int maximumBytes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes.Length > maximumBytes) throw new IOException("output-bound");
            if (path == "-")
            {
                await standardOutput.WriteAsync(bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                await standardOutput.FlushAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                return;
            }
            throw new IOException("protected-output-required");
        }

        public async ValueTask<CliPublicationResult> WriteArtifactAsync(string path, ArtifactKind kind,
            ReadOnlyMemory<byte> bytes, int maximumBytes, CancellationToken cancellationToken)
        {
            if (bytes.Length > maximumBytes) throw new IOException("output-bound");
            if (path == "-")
            {
                if (!ArtifactPolicy.TryProjectPublic(kind, bytes, out ReadOnlyMemory<byte> projection))
                    throw new IOException("protected-output-required");
                await WriteAsync(path, projection, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                return new([new(null, DeliveredToStandardOutput: true)]);
            }
            ProtectedArtifactPreparation preparation;
            try { preparation = await _protectedWriter.PrepareAsync(kind, path, bytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new([new(null)], Cancelled: true);
            }
            ProtectedArtifactCommitResult? result = null;
            bool unknown = false;
            bool cleanupFailed = false;
            bool cancelled = false;
            try { result = await preparation.CommitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                result = preparation.EstablishedResult;
                unknown = result is null && preparation.CommitStarted;
                cancelled = true;
            }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                // Containment reason: Preserve any established publication receipt; if none exists, report the exceptional commit as unknown.
                result = preparation.EstablishedResult; unknown = result is null;
            }
            finally
            {
                try { preparation.Dispose(); }
                catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
                {
                    // Containment reason: Record disposal failure without replacing the publication receipt or cancellation outcome.
                    cleanupFailed = true;
                }
                cleanupFailed |= preparation.CleanupFailed;
            }
            return new([new(result, unknown)], CleanupFailed: cleanupFailed || result?.CleanupFailed == true,
                Cancelled: cancelled || cancellationToken.IsCancellationRequested);
        }

        public async ValueTask<CliPublicationResult> WriteBundleAsync(
            IReadOnlyList<DefinitionArtifact> artifacts, string directory, int maximumBytes,
            Action<string, CliPublicationOutcome> outcomeObserver, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(outcomeObserver);
            if (artifacts.Any(item => item.ByteLength > maximumBytes))
                throw new IOException("output-bound");
            ProtectedArtifactBundleResult result = await ProtectedArtifactBundlePublisher.PublishAsync(
                _protectedWriter, artifacts, directory,
                outcome => outcomeObserver(outcome.ArtifactId, new(outcome.Result, outcome.IsUnknown)), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            return new(result.Outcomes.Select(item => new CliPublicationOutcome(item.Result, item.IsUnknown)).ToArray(),
                CleanupFailed: result.CleanupFailed, Cancelled: result.CompletionCode == ProtectedArtifactBundleCompletionCode.Cancelled);
        }
    }
}
