using System.Text.Json;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Cli.IO;

/// <summary>Supplies bounded local schema documents without granting Core filesystem or network authority.</summary>
internal static class DefinitionSchemaSourceFiles
{
    internal static async ValueTask<DefinitionSchemaImportResult> ImportAsync(ICliAuthoringFiles files, int maximumBytes,
        string path, bool acceptBoundedSemantics,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (path == "-") throw new DefinitionFileException("definition-local-file-required");
        path = Path.GetFullPath(path);
        string root = Path.GetDirectoryName(path)!;
        using CliInputBuffer sourceInput = await files.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        ReadOnlyMemory<byte> source = sourceInput.Bytes;
        var inputs = new List<CliInputBuffer>();
        try
        {
            var references = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
            var pending = new Queue<(string Name, ReadOnlyMemory<byte> Bytes)>();
            pending.Enqueue(("", source));
            int total = source.Length;
            while (pending.TryDequeue(out var item))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using JsonDocument document = JsonDocument.Parse(item.Bytes, new JsonDocumentOptions { MaxDepth = 64 });
                foreach (string reference in References(document.RootElement, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string name = reference.Split('#')[0];
                    if (name.Length == 0) continue;
                    ValidateName(name);
                    name = item.Name[..(item.Name.LastIndexOf('/') + 1)] + name;
                    if (references.ContainsKey(name)) continue;
                    if (references.Count >= 63) throw new DefinitionFileException("schema-reference-bound");
                    string candidate = Resolve(root: root, name: name);
                    CliInputBuffer input = await files.ReadAsync(candidate, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
                    inputs.Add(input);
                    ReadOnlyMemory<byte> bytes = input.Bytes;
                    if (bytes.Length > maximumBytes - total) throw new DefinitionFileException("schema-reference-bound");
                    total += bytes.Length;
                    references.Add(name, bytes);
                    pending.Enqueue((name, bytes));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            DefinitionSchemaImportResult result = DefinitionSchemaImporter.Import(source, references, acceptBoundedSemantics);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            foreach (CliInputBuffer input in inputs) input.Dispose();
        }
    }

    private static void ValidateName(string name)
    {
        if (name.Length > 256 || name.StartsWith('/') || name.AsSpan().ContainsAny(":\\?%")
            || name.Split('/').Any(part => part is "" or "." or ".." || part.Any(character => character < ' ' || character == 0x7f)))
            throw new DefinitionFileException("schema-reference-unsupported");
    }

    private static string Resolve(string root, string name)
    {
        string candidate = Path.GetFullPath(Path.Combine(path1: root, path2: name));
        string relative = Path.GetRelativePath(relativeTo: root, path: candidate);
        if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative == "..")
            throw new DefinitionFileException("schema-reference-unsupported");
        return candidate;
    }

    private static IEnumerable<string> References(JsonElement value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in value.EnumerateObject())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (property.Name == "$ref" && property.Value.ValueKind == JsonValueKind.String)
                    yield return property.Value.GetString()!;
                else if (property.Name is not ("default" or "examples"))
                    foreach (string reference in References(property.Value, cancellationToken)) yield return reference;
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in value.EnumerateArray())
                foreach (string reference in References(item, cancellationToken)) yield return reference;
    }
}
