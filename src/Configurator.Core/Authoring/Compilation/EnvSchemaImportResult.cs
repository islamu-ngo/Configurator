namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Dotenv;

public enum EnvSchemaUnsupportedPolicy { Fail, ManualSecret }
public enum EnvSchemaMetadata { Direct, Reviewed }
public enum EnvSchemaLiteralState { Absent, Empty, Present }

public readonly record struct EnvSchemaPosition
{
    public required int Line { get; init; }
    public required int Column { get; init; }
    public int ItemOrdinal { get; init; }
    public int EndColumn { get; init; }
    public int DocumentOrdinal { get; init; }
}

/// <summary>A refusal code and a numeric path into the source, without source text or a file name.</summary>
public sealed record EnvSchemaDiagnostic(string Code, EnvSchemaPosition Path);
public sealed class EnvSchemaField
{
    internal EnvSchemaField(string key, EnvSchemaPosition position, string type, bool required,
        bool sensitive, bool internalField, bool requiresManualInput, EnvSchemaLiteralState literal,
        string? publicDefault, ImmutableArray<string> tags, bool derived)
    {
        (Key, Position, Type, Required, Sensitive, Internal, RequiresManualInput, Literal, PublicDefault, Derived)
            = (key, position, type, required, sensitive, internalField, requiresManualInput, literal, publicDefault, derived);
        Tags = tags;
    }

    public string Key { get; }
    public EnvSchemaPosition Position { get; }
    public string Type { get; }
    public bool Required { get; }
    public bool Sensitive { get; }
    public bool Internal { get; }
    public bool RequiresManualInput { get; }
    public EnvSchemaLiteralState Literal { get; }
    public string? PublicDefault { get; }
    public IReadOnlyList<string> Tags { get; }
    public bool Derived { get; }
}

public sealed record EnvSchemaImportOptions
{
    public EnvSchemaImportOptions(EnvironmentDestinationDialect Dialect,
        EnvSchemaUnsupportedPolicy Unsupported = EnvSchemaUnsupportedPolicy.Fail,
        EnvSchemaMetadata Metadata = EnvSchemaMetadata.Direct,
        ImmutableArray<string> Pick = default, ImmutableArray<string> Omit = default,
        ImmutableArray<string> Bind = default, int DocumentOrdinal = 0)
    {
        (this.Dialect, this.Unsupported, this.Metadata, this.DocumentOrdinal) = (Dialect, Unsupported, Metadata, DocumentOrdinal);
        this.Pick = Pick.IsDefault ? null : Pick;
        this.Omit = Omit.IsDefault ? null : Omit;
        this.Bind = Bind.IsDefault ? null : Bind;
    }

    public EnvironmentDestinationDialect Dialect { get; init; }
    public EnvSchemaUnsupportedPolicy Unsupported { get; init; }
    public EnvSchemaMetadata Metadata { get; init; }
    public IReadOnlyList<string>? Pick { get; }
    public IReadOnlyList<string>? Omit { get; }
    public IReadOnlyList<string>? Bind { get; }
    public int DocumentOrdinal { get; init; }
}

public sealed record EnvSchemaScaffoldIdentity
{
    public required Guid FamilyId { get; init; }
    public required long Revision { get; init; }
    public required string ProjectId { get; init; }
    public required string Name { get; init; }
    public required string ApplicationVersion { get; init; }
    public string? Publisher { get; init; }
}

public sealed record EnvSchemaTransformation(DefinitionSchemaTransformation Entry, EnvSchemaPosition Position);

public sealed class EnvSchemaImportResult
{
    internal EnvSchemaImportResult(EnvSchemaCandidate? candidate, ImmutableArray<EnvSchemaDiagnostic> diagnostics,
        ImmutableArray<EnvSchemaTransformation> locatedTransformations)
    {
        (Candidate, Diagnostics, LocatedTransformations) = (candidate, diagnostics, locatedTransformations);
        Transformations = locatedTransformations.Select(row => row.Entry).ToImmutableArray();
    }

    public EnvSchemaCandidate? Candidate { get; }
    public IReadOnlyList<EnvSchemaDiagnostic> Diagnostics { get; }
    public IReadOnlyList<EnvSchemaTransformation> LocatedTransformations { get; }
    public IReadOnlyList<DefinitionSchemaTransformation> Transformations { get; }
}

/// <summary>Sanitized declarations, not answers, authority, or a release.</summary>
public sealed class EnvSchemaCandidate
{
    private readonly JsonObject _configuration;
    private readonly JsonObject _bindings;
    internal EnvSchemaMetadata Metadata { get; }
    public EnvironmentDestinationDialect Dialect { get; }
    public JsonElement Configuration
    {
        get { using var document = JsonDocument.Parse(_configuration.ToJsonString()); return document.RootElement.Clone(); }
    }
    public IReadOnlyList<EnvSchemaField> Fields { get; }
    public IReadOnlyList<string> Bindings { get; }
    public JsonElement Outputs => Snapshot(BuildOutputs());

    internal EnvSchemaCandidate(JsonObject configuration, ImmutableArray<EnvSchemaField> fields,
        JsonObject bindings, EnvSchemaImportOptions options)
        => (_configuration, Fields, _bindings, Bindings, Metadata, Dialect)
            = (configuration, fields, bindings, bindings.Select(x => x.Key).ToImmutableArray(), options.Metadata, options.Dialect);

    public DefinitionAuthoringDocument CreateScaffold(EnvSchemaScaffoldIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var project = new JsonObject { ["id"] = identity.ProjectId, ["name"] = identity.Name };
        if (identity.Publisher is { } publisher) project["publisher"] = publisher;
        var root = new JsonObject
        {
            ["$schema"] = DefinitionAuthoringCodec.SchemaId,
            ["identity"] = new JsonObject { ["familyId"] = identity.FamilyId.ToString("D"), ["revision"] = identity.Revision },
            ["project"] = project,
            ["applicationVersions"] = new JsonArray(identity.ApplicationVersion),
            ["configuration"] = _configuration.DeepClone(),
            ["outputs"] = BuildOutputs()
        };
        var source = DefinitionAuthoringCodec.ParseJson(System.Text.Encoding.UTF8.GetBytes(root.ToJsonString()));
        _ = DefinitionAuthoringCompiler.Compile(source);
        return source;
    }

    private JsonObject BuildOutputs()
    {
        return new JsonObject
        {
            [".env"] = _bindings.Count == 0 ? new JsonObject
            {
                ["format"] = "dotenv",
                ["environmentDialect"] = Dialect == EnvironmentDestinationDialect.DockerRun
                    ? "docker-run" : "compose",
                ["projection"] = new JsonObject { ["op"] = "omit" }
            } : new JsonObject
            {
                ["format"] = "dotenv",
                ["environmentDialect"] = Dialect == EnvironmentDestinationDialect.DockerRun
                    ? "docker-run" : "compose",
                ["bindings"] = _bindings.DeepClone()
            }
        };
    }

    private static JsonElement Snapshot(JsonObject value)
    {
        using var document = JsonDocument.Parse(value.ToJsonString());
        return document.RootElement.Clone();
    }
}
