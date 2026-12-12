namespace Configurator.Core.Composition;

using System.Buffers;
using System.Text;

/// <summary>Value-safe parser coordinate in original raw UTF-8 source bytes.</summary>
internal readonly record struct CompositionSourceLocation
{
    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    internal CompositionSourceLocation(int line, int column, long byteOffset)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value: line, other: 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(value: column, other: 1);
        ArgumentOutOfRangeException.ThrowIfNegative(byteOffset);
        Line = line;
        Column = column;
        ByteOffset = byteOffset;
    }

    internal int Line { get; }
    internal int Column { get; }
    internal long ByteOffset { get; }

    internal static int Utf8BomLength(ReadOnlySpan<byte> originalBytes) =>
        originalBytes.StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;

    internal static CompositionSourceLocation FromUtf8ByteOffset(
        ReadOnlySpan<byte> originalBytes, int bomBytes, long contentByteOffset, bool standaloneCrBreaksLine)
    {
        int clampedContent = (int)Math.Clamp(value: contentByteOffset, min: 0, max: Math.Max(val1: 0, val2: originalBytes.Length - bomBytes));
        return ScanUtf8(originalBytes, bomBytes: bomBytes, target: bomBytes + clampedContent, standaloneCrBreaksLine, InvalidUtf8.CountByte);
    }

    internal static CompositionSourceLocation FromInvalidUtf8(
        ReadOnlySpan<byte> originalBytes, int bomBytes, bool standaloneCrBreaksLine) =>
        ScanUtf8(originalBytes, bomBytes: bomBytes, target: originalBytes.Length, standaloneCrBreaksLine, InvalidUtf8.Stop);

    private enum InvalidUtf8 { CountByte, Stop }

    private static CompositionSourceLocation ScanUtf8(ReadOnlySpan<byte> bytes, int bomBytes, int target,
        bool standaloneCrBreaksLine, InvalidUtf8 invalid)
    {
        int line = 1;
        int column = 1;
        int index = bomBytes;
        while (index < target)
        {
            bool beforeLf = index + 1 < bytes.Length && bytes[index + 1] == (byte)'\n';
            int newline = LineBreakWidth((char)bytes[index], beforeLf, target - index, standaloneCrBreaksLine);
            if (newline > 0)
            {
                line++;
                column = 1;
                index += newline;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(bytes[index..target], out _, out int consumed);
            if (status != OperationStatus.Done || consumed <= 0)
            {
                if (invalid == InvalidUtf8.Stop) return new CompositionSourceLocation(line: line, column: column, index);
                consumed = 1;
            }
            column++;
            index += consumed;
        }
        return new CompositionSourceLocation(line: line, column: column, target);
    }

    // A coordinate between CR and LF still belongs to the previous line.
    private static int LineBreakWidth(char current, bool beforeLf, int remaining, bool standaloneCrBreaksLine)
    {
        if (current == '\n') return 1;
        if (current != '\r') return 0;
        if (beforeLf) return remaining > 1 ? 2 : 0;
        return standaloneCrBreaksLine ? 1 : 0;
    }

    internal static CompositionSourceLocation FromJsonLineAndBytePosition(
        ReadOnlySpan<byte> originalBytes, int bomBytes, long? zeroBasedLine, long? zeroBasedBytePositionInLine,
        long fallbackContentByteOffset)
    {
        if (zeroBasedLine is { } targetLine and >= 0 && zeroBasedBytePositionInLine is { } byteInLine and >= 0)
        {
            ReadOnlySpan<byte> content = originalBytes[bomBytes..];
            long currentLine = 0;
            int lineStart = 0;
            for (int index = 0; index < content.Length && currentLine < targetLine; index++)
            {
                if (content[index] == (byte)'\n')
                {
                    currentLine++;
                    lineStart = index + 1;
                }
            }

            if (currentLine == targetLine)
            {
                long contentOffset = Math.Min(val1: (long)lineStart + byteInLine, val2: content.Length);
                return FromUtf8ByteOffset(originalBytes, bomBytes, contentOffset, standaloneCrBreaksLine: false);
            }
        }

        return FromUtf8ByteOffset(originalBytes, bomBytes, fallbackContentByteOffset, standaloneCrBreaksLine: false);
    }

    internal static CompositionSourceLocation FromTextCharIndex(string textWithoutBom, int bomBytes, long charIndex)
    {
        int target = (int)Math.Clamp(value: charIndex, min: 0, max: textWithoutBom.Length);
        int line = 1;
        int column = 1;
        long byteOffset = bomBytes;
        int index = 0;

        while (index < target)
        {
            bool beforeLf = index + 1 < textWithoutBom.Length && textWithoutBom[index + 1] == '\n';
            int newline = LineBreakWidth(textWithoutBom[index], beforeLf, target - index, standaloneCrBreaksLine: true);
            if (newline > 0)
            {
                line++;
                column = 1;
                byteOffset += newline;
                index += newline;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf16(textWithoutBom.AsSpan(start: index, length: target - index), out Rune rune, out int charsConsumed);
            if (status == OperationStatus.Done && charsConsumed > 0)
            {
                column++;
                byteOffset += rune.Utf8SequenceLength;
                index += charsConsumed;
            }
            else
            {
                column++;
                byteOffset++;
                index++;
            }
        }

        return new CompositionSourceLocation(line: line, column: column, byteOffset);
    }
}
