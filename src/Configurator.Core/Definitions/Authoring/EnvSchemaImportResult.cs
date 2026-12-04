namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Dotenv;

public enum EnvSchemaUnsupportedPolicy { Fail, ManualSecret }
public enum EnvSchemaMetadata { Direct, Reviewed }
public enum EnvSchemaLiteralState { Absent, Empty, Present }
public readonly record struct EnvSchemaPosition(int Line, int Column, int ItemOrdinal = 0,
    int EndColumn = 0, int DocumentOrdinal = 0);
public sealed record EnvSchemaDiagnostic(string Code, EnvSchemaPosition Position);
public sealed record EnvSchemaField(string Key, EnvSchemaPosition Position, string Type, bool Required,
    bool Sensitive, bool Internal, bool ManualSecret, EnvSchemaLiteralState Literal, string? PublicDefault)
{
    public ImmutableArray<string> Tags { get; init; } = [];
    public bool Derived { get; init; }
}
public sealed record EnvSchemaImportOptions(EnvironmentDestinationDialect Dialect,
    EnvSchemaUnsupportedPolicy Unsupported = EnvSchemaUnsupportedPolicy.Fail,
    EnvSchemaMetadata Metadata = EnvSchemaMetadata.Direct,
    ImmutableArray<string> Pick = default, ImmutableArray<string> Omit = default,
    ImmutableArray<string> Bind = default, int DocumentOrdinal = 0);
public sealed record EnvSchemaScaffoldIdentity(Guid FamilyId, long Revision, string ProjectId,
    string Name, string ApplicationVersion, string? Publisher = null);
public sealed record EnvSchemaTransformation(DefinitionSchemaTransformation Entry, EnvSchemaPosition Position);

public sealed class EnvSchemaImportResult
{
    internal EnvSchemaImportResult(EnvSchemaCandidate? candidate, ImmutableArray<EnvSchemaDiagnostic> diagnostics,
        ImmutableArray<EnvSchemaTransformation> locatedTransformations)
        => (Candidate, Diagnostics, LocatedTransformations) = (candidate, diagnostics, locatedTransformations);

    public EnvSchemaCandidate? Candidate { get; }
    public ImmutableArray<EnvSchemaDiagnostic> Diagnostics { get; }
    public ImmutableArray<EnvSchemaTransformation> LocatedTransformations { get; }
    public ImmutableArray<DefinitionSchemaTransformation> Transformations => [.. LocatedTransformations.Select(row => row.Entry)];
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
    public ImmutableArray<EnvSchemaField> Fields { get; }
    public ImmutableArray<string> Bindings { get; }
    public JsonElement Outputs => Snapshot(BuildOutputs());

    internal EnvSchemaCandidate(JsonObject configuration, ImmutableArray<EnvSchemaField> fields,
        JsonObject bindings, EnvSchemaImportOptions options)
        => (_configuration, Fields, _bindings, Bindings, Metadata, Dialect)
            = (configuration, fields, bindings, [.. bindings.Select(x => x.Key)], options.Metadata, options.Dialect);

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
                ["format"] = "dotenv", ["environmentDialect"] = Dialect == EnvironmentDestinationDialect.DockerRun
                    ? "docker-run" : "compose", ["projection"] = new JsonObject { ["op"] = "omit" }
            } : new JsonObject
            {
                ["format"] = "dotenv", ["environmentDialect"] = Dialect == EnvironmentDestinationDialect.DockerRun
                    ? "docker-run" : "compose", ["bindings"] = _bindings.DeepClone()
            }
        };
    }

    private static JsonElement Snapshot(JsonObject value)
    {
        using var document = JsonDocument.Parse(value.ToJsonString());
        return document.RootElement.Clone();
    }
}
