using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using static Configurator.Cli.Execution.Handlers.CliDefinitionAuthoring;

namespace Configurator.Cli.Execution.Handlers;

internal static class CliDefinitionInitializationHandler
{
    private static readonly string[] SecretTerms = ["TOKEN", "PASSWORD", "SECRET", "CREDENTIAL", "PRIVATE_KEY", "API_KEY", "CONNECTION_STRING"];

    internal static async Task<CliCommandResult> ExecuteAsync(DefinitionInitRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, CancellationToken cancellationToken)
    {
        string root = command.Root ?? ".";
        if (command.FromEnvSchema is { } envSchema)
            return await CliEnvironmentInitialization.ExecuteAsync(command, invocation, ledger, sourcePath: envSchema, root: root, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        if (command.ForkFrom is { } fork)
            return await ForkAsync(command, invocation, ledger, fork, cancellationToken)
                .ConfigureAwait(continueOnCapturedContext: false);
        if (ValidateScaffold(command) is { } refusal) return refusal;
        return await ScaffoldAsync(command, invocation, ledger, root, cancellationToken)
            .ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<CliCommandResult> ForkAsync(DefinitionInitRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, string forkFrom, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        if (command.Output is null || command.FromSchema is not null || command.FromEnvExample is not null)
            return CliResults.Failure(CliExitCode.Usage, "definition-fork-options");
        using CliInputBuffer original = await files.ReadAsync(forkFrom, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        bool yaml = IsYaml(forkFrom);
        if (command.Format is not null && command.Format != (yaml ? "yaml" : "json") || IsYaml(command.Output) != yaml)
            return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        RejectSourceDestination(source: forkFrom, destination: command.Output, rejectDiscoveryCandidates: false);
        byte[] fork = DefinitionAuthoringIdentityEditor.Fork(original.Bytes, yaml, Guid.NewGuid());
        Definition definition = DefinitionAuthoringCompiler.Compile(Parse(fork, yaml, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult forkResult = Receipt("authoring-source", yaml, fork, status: "not-attempted", digest: definition.Digest.Value);
        ledger.Plan(forkResult);
        using ICliPublicFilePreparation preparedFork = files.PrepareCreate(command.Output, fork, maximumBytes, acceptIdentical: false);
        return await PublishAsync([preparedFork], forkResult, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static CliCommandResult? ValidateScaffold(DefinitionInitRequest command)
    {
        if (command.ProjectId is null || command.ProjectName is null || command.ApplicationVersion is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-project-metadata-required");
        if (command.FromSchema is not null && command.FromEnvExample is not null)
            return CliResults.Failure(CliExitCode.Usage, "definition-scaffold-conflict");
        if (command.AcceptBoundedSemantics && command.FromSchema is null)
            return CliResults.Failure(CliExitCode.Usage, "definition-schema-required");
        return null;
    }

    private static string SourceFormat(DefinitionInitRequest command) =>
        command.Format ?? (command.Output is null || IsYaml(command.Output) ? "yaml" : "json");

    private static async Task<CliCommandResult> ScaffoldAsync(DefinitionInitRequest command, CliExecution invocation,
        CliOutcomeLedger ledger, string root, CancellationToken cancellationToken)
    {
        ICliAuthoringFiles files = invocation.Io.AuthoringFiles;
        int maximumBytes = invocation.Io.MaximumBytes;
        string format = SourceFormat(command);
        if (format is not ("yaml" or "json")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        string output = command.Output ?? Path.Combine(path1: root, path2: format == "yaml" ? "configurator.yaml" : "configurator.json");
        if (command.Output is null)
            foreach (string name in SourceNames)
                if (await files.ExistsAsync(Path.Combine(path1: root, path2: name), cancellationToken).ConfigureAwait(continueOnCapturedContext: false))
                    throw new DefinitionFileException("definition-output-conflict");
        if (IsYaml(output) != (format == "yaml")) return CliResults.Failure(CliExitCode.Usage, "definition-source-format");
        (JsonObject configuration, IReadOnlyList<DefinitionSchemaTransformation> transformations) =
            await ConfigurationAsync(command, files, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        JsonObject source = CreateSource(command, configuration);
        byte[] bytes = CliDefinitionScaffold.Serialize(source, format == "yaml", cancellationToken);
        Definition compiled = DefinitionAuthoringCompiler.Compile(Parse(bytes, format == "yaml", cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        CliCommandResult result = Receipt("authoring-source", format == "yaml", bytes, status: "not-attempted", digest: compiled.Digest.Value) with
        { Diagnostics = transformations.Select(TransformationDiagnostic).ToArray() };
        ledger.Plan(result);
        using ICliPublicFilePreparation preparedSource = files.PrepareCreate(output, bytes, maximumBytes, acceptIdentical: false);
        return await PublishAsync([preparedSource], result, ledger, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
    }

    private static async Task<(JsonObject Configuration, IReadOnlyList<DefinitionSchemaTransformation> Transformations)> ConfigurationAsync(
        DefinitionInitRequest command, ICliAuthoringFiles files, int maximumBytes, CancellationToken cancellationToken)
    {
        JsonObject configuration = new() { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false };
        IReadOnlyList<DefinitionSchemaTransformation> transformations = [];
        if (command.FromSchema is not null)
        {
            DefinitionSchemaImportResult imported = await DefinitionSchemaSourceFiles.ImportAsync(files, maximumBytes,
                command.FromSchema, command.AcceptBoundedSemantics, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            configuration = JsonNode.Parse(imported.Configuration.GetRawText())!.AsObject();
            transformations = imported.Transformations;
        }
        else if (command.FromEnvExample is not null)
        {
            using CliInputBuffer example = await files.ReadAsync(command.FromEnvExample, maximumBytes, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            configuration["properties"] = EnvironmentKeys(example.Bytes, cancellationToken);
        }
        return (configuration, transformations);
    }

    private static JsonObject CreateSource(DefinitionInitRequest command, JsonObject configuration)
    {
        bool environment = command.FromEnvExample is not null;
        JsonObject outputs = new()
        {
            [environment ? ".env" : "config.json"] = new JsonObject { ["format"] = environment ? "dotenv" : "json" }
        };
        JsonObject source = CliDefinitionScaffold.Create(command, configuration: configuration, outputs: outputs);
        if (environment)
        {
            var bindings = new JsonObject();
            foreach ((string name, _) in configuration["properties"]!.AsObject())
                bindings[name] = new JsonObject
                {
                    ["scope"] = "root",
                    ["path"] = DefinitionPath.FromSegments([name]).ToPointer()
                };
            source["outputs"]![".env"]!["bindings"] = bindings;
        }
        return source;
    }

    internal static CliMachineDiagnostic TransformationDiagnostic(DefinitionSchemaTransformation transformation)
    {
        string location = "/schema/documents/" + transformation.DocumentOrdinal.ToString(CultureInfo.InvariantCulture)
            + transformation.Location;
        // The machine envelope bounds diagnostic pointers; retain the nearest representable schema ancestor.
        while (location.Length > 256 || location.Any(char.IsControl))
            location = location[..location.LastIndexOf('/')];
        return new(Code: CliResults.Lower(transformation.Code), Path: location, Severity: transformation.Classification switch
        {
            "unsupported" => "error",
            "advisory" or "discarded" => "warning",
            _ => "info"
        });
    }

    private static JsonObject EnvironmentKeys(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fields = new JsonObject();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes.Span);
        foreach (string line in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            int equals = trimmed.IndexOf('=', StringComparison.Ordinal);
            string key = equals < 0 ? "" : trimmed[..equals];
            if (key.StartsWith("export ", StringComparison.Ordinal)) key = key[7..];
            if (!ValidKey(key) || !keys.Add(key) || keys.Count > 1024)
                throw new DefinitionFileException("definition-env-example-invalid");
            bool secret = SecretTerms.Any(term => key.Contains(term, StringComparison.OrdinalIgnoreCase));
            fields[key] = new JsonObject
            {
                ["type"] = "string",
                ["x-configurator"] = new JsonObject { ["sensitivity"] = secret ? "secret" : "sensitive" }
            };
        }
        return fields;
    }

    private static bool ValidKey(string key) =>
        key.Length is >= 1 and <= 128 && (char.IsAsciiLetter(key[0]) || key[0] == '_') &&
        key.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
