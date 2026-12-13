namespace Configurator.Browser.Interop.Files;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Configurator.Core.Composition;
using Microsoft.JSInterop;

/// <summary>Owns the bounded private delivery container for one prepared artifact snapshot.</summary>
internal sealed class BrowserArtifactBundleExport(IJSRuntime javascript) : IAsyncDisposable
{
    private readonly BrowserArtifactExport _export = new(javascript);
    public bool HasOutput => _export.HasOutput;
    public bool SetOutput(IReadOnlyList<(string FileName, ReadOnlyMemory<byte> Bytes)> entries, bool archive,
        CancellationToken cancellationToken = default)
    {
        _export.SetOutput(ReadOnlyMemory<byte>.Empty, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (entries.Count is < 1 or > 64) return false;
        if (!TryMeasureSource(entries, cancellationToken, out long sourceBytes)) return false;
        long deliveryBytes = sourceBytes;
        if (!archive && entries.Count > 1)
            foreach (var entry in entries) deliveryBytes += Encoding.UTF8.GetByteCount($"--- {entry.FileName} ---\n")
                + (entry.Bytes.Span.EndsWith("\n"u8) ? 1 : 2);
        if (deliveryBytes > CompositionLimits.DefaultAggregateSourceBytes) return false;
        using var output = new BoundedOutput(archive ? CompositionLimits.DefaultAggregateSourceBytes : checked((int)deliveryBytes));
        try
        {
            if (archive)
                WriteArchive(output, entries, cancellationToken);
            else
                WriteText(output, entries, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _export.SetOutput(output.GetBuffer().AsMemory(0, checked((int)output.Length)), cancellationToken);
            return true;
        }
        catch (DeliveryLimitException) { return false; }
        finally { CryptographicOperations.ZeroMemory(output.GetBuffer()); }
    }

    private static bool TryMeasureSource(IReadOnlyList<(string FileName, ReadOnlyMemory<byte> Bytes)> entries,
        CancellationToken cancellationToken, out long sourceBytes)
    {
        sourceBytes = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sourceBytes += entry.Bytes.Length;
            if (sourceBytes > CompositionLimits.DefaultAggregateSourceBytes || !PortableName(entry.FileName)
                || !names.Add(entry.FileName)) return false;
        }
        return true;
    }

    private static void WriteArchive(BoundedOutput output, IReadOnlyList<(string FileName, ReadOnlyMemory<byte> Bytes)> entries,
        CancellationToken cancellationToken)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ZipArchiveEntry file = zip.CreateEntry(entry.FileName, CompressionLevel.Fastest);
            file.LastWriteTime = new DateTimeOffset(year: 1980, month: 1, day: 1, hour: 0, minute: 0, second: 0, TimeSpan.Zero);
            file.ExternalAttributes = 0;
            using Stream target = file.Open();
            target.Write(entry.Bytes.Span);
        }
    }

    private static void WriteText(BoundedOutput output, IReadOnlyList<(string FileName, ReadOnlyMemory<byte> Bytes)> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 1)
        {
            output.Write(entries[0].Bytes.Span);
            return;
        }
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] header = Encoding.UTF8.GetBytes($"--- {entry.FileName} ---\n");
            output.Write(header);
            output.Write(entry.Bytes.Span);
            output.Write(entry.Bytes.Span.EndsWith("\n"u8) ? "\n"u8 : "\n\n"u8);
        }
    }

    private static bool PortableName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 128 || name is "." or ".." || name.EndsWith('.')
            || !name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')) return false;
        return IsPortableStem(name.Split('.')[0]);
    }

    private static bool IsPortableStem(string stem)
    {
        return !stem.Equals("CON", StringComparison.OrdinalIgnoreCase) && !stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            && !stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) && !stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            && !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && char.IsAsciiDigit(stem[3]));
    }

    private sealed class DeliveryLimitException : IOException
    {
        public DeliveryLimitException() { }
        public DeliveryLimitException(string message) : base(message) { }
        public DeliveryLimitException(string message, Exception innerException) : base(message, innerException) { }
    }

    private sealed class BoundedOutput : MemoryStream
    {
        internal BoundedOutput(int capacity) : base(new byte[capacity], 0, capacity, writable: true, publiclyVisible: true)
        {
            SetLength(0);
        }
        private void Check(int count)
        {
            if (count < 0 || Position + count > Capacity) throw new DeliveryLimitException();
        }
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset: offset, count: count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
        public override void SetLength(long value)
        {
            if (value > Capacity) throw new DeliveryLimitException();
            base.SetLength(value);
        }
    }
    public Task<bool> CopyAsync() => _export.CopyAsync();
    public Task<bool> DownloadAsync() => _export.DownloadAsync(fileName: "configuration.zip", mediaType: "application/zip");
    public ValueTask InvalidateAsync() => _export.InvalidateAsync();
    public ValueTask DisposeAsync() => _export.DisposeAsync();
}
