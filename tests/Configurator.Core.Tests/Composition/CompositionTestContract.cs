namespace Configurator.Core.Tests;

using System.Reflection;

internal static class CompositionTestContract
{
    internal const string CompilerTypeName =
        "Configurator.Core.Composition.CompositionCompiler";

    internal static readonly CompositionLimit[] Limits =
    [
        new("aggregate-source-bytes", 4_194_304),
        new("yaml-documents", 1),
        new("parser-events", 131_072),
        new("normalized-nodes", 65_536),
        new("nesting-depth", 32),
        new("mapping-entries", 4_096),
        new("sequence-entries", 4_096),
        new("scalar-characters", 65_536),
        new("aggregate-scalar-characters", 1_048_576),
        new("directories", 256),
        new("files", 1_024),
        new("entries-per-directory", 256),
        new("relative-path-characters", 512),
        new("path-depth", 16),
        new("per-file-bytes", 524_288),
        new("aggregate-directory-bytes", 4_194_304),
        new("aggregate-directory-nodes", 65_536)
    ];

    internal static readonly CompositionVector[] Vectors =
    [
        new(CompositionMatrix.KeyShape, Case: "duplicate-exact", ExpectedCode: "duplicate-key"),
        new(CompositionMatrix.KeyShape, Case: "duplicate-case", ExpectedCode: "key-collision"),
        new(CompositionMatrix.KeyShape, Case: "duplicate-normalization", ExpectedCode: "key-collision"),
        new(CompositionMatrix.KeyShape, Case: "non-scalar-key", ExpectedCode: "invalid-key"),
        new(CompositionMatrix.KeyShape, Case: "null-key", ExpectedCode: "invalid-key"),

        new(CompositionMatrix.YamlGrammar, Case: "alias", ExpectedCode: "unsupported-yaml-grammar"),
        new(CompositionMatrix.YamlGrammar, Case: "anchor", ExpectedCode: "unsupported-yaml-grammar"),
        new(CompositionMatrix.YamlGrammar, Case: "tag", ExpectedCode: "unsupported-yaml-grammar"),
        new(CompositionMatrix.YamlGrammar, Case: "merge-key", ExpectedCode: "unsupported-yaml-grammar"),
        new(CompositionMatrix.YamlGrammar, Case: "directive", ExpectedCode: "unsupported-yaml-grammar"),
        new(CompositionMatrix.YamlGrammar, Case: "unsupported-node", ExpectedCode: "unsupported-yaml-grammar"),

        new(CompositionMatrix.ScalarParity, Case: "quoted-string", ExpectedCode: "accepted"),
        new(CompositionMatrix.ScalarParity, Case: "unquoted-string", ExpectedCode: "accepted"),
        new(CompositionMatrix.ScalarParity, Case: "boolean-exact", ExpectedCode: "accepted"),
        new(CompositionMatrix.ScalarParity, Case: "integer-invariant", ExpectedCode: "accepted"),
        new(CompositionMatrix.ScalarParity, Case: "null-exact", ExpectedCode: "accepted"),
        new(CompositionMatrix.ScalarParity, Case: "locale-number", ExpectedCode: "invalid-scalar"),

        new(CompositionMatrix.DocumentShape, Case: "empty-stream", ExpectedCode: "invalid-document"),
        new(CompositionMatrix.DocumentShape, Case: "empty-document", ExpectedCode: "invalid-document"),
        new(CompositionMatrix.DocumentShape, Case: "scalar-root", ExpectedCode: "invalid-document"),
        new(CompositionMatrix.DocumentShape, Case: "sequence-root", ExpectedCode: "invalid-document"),
        new(CompositionMatrix.DocumentShape, Case: "multiple-documents", ExpectedCode: "invalid-document"),
        new(CompositionMatrix.DocumentShape, Case: "trailing-document-content", ExpectedCode: "invalid-document"),

        new(CompositionMatrix.ParserCeilings, Case: "exact-boundary", ExpectedCode: "accepted"),
        new(CompositionMatrix.ParserCeilings, Case: "boundary-plus-one", ExpectedCode: "limit-exceeded"),
        new(CompositionMatrix.ParserCeilings, Case: "checked-overflow", ExpectedCode: "limit-exceeded"),

        new(CompositionMatrix.PathSafety, Case: "rooted-path", ExpectedCode: "unsafe-path"),
        new(CompositionMatrix.PathSafety, Case: "absolute-path", ExpectedCode: "unsafe-path"),
        new(CompositionMatrix.PathSafety, Case: "parent-traversal", ExpectedCode: "unsafe-path"),
        new(CompositionMatrix.PathSafety, Case: "escaped-root", ExpectedCode: "unsafe-path"),
        new(CompositionMatrix.PathSafety, Case: "overlong-path", ExpectedCode: "limit-exceeded"),
        new(CompositionMatrix.PathSafety, Case: "reserved-name", ExpectedCode: "unsafe-path"),
        new(CompositionMatrix.PathSafety, Case: "normalization-collision", ExpectedCode: "path-collision"),

        new(CompositionMatrix.FilesystemIdentity, Case: "symbolic-link", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "reparse-point", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "junction", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "hard-link", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "special-file", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "cycle", ExpectedCode: "unsafe-entry"),
        new(CompositionMatrix.FilesystemIdentity, Case: "unsupported-semantics", ExpectedCode: "unsupported-filesystem"),

        new(CompositionMatrix.DirectoryMutation, Case: "added-after-discovery", ExpectedCode: "source-changed"),
        new(CompositionMatrix.DirectoryMutation, Case: "removed-after-discovery", ExpectedCode: "source-changed"),
        new(CompositionMatrix.DirectoryMutation, Case: "renamed-after-discovery", ExpectedCode: "source-changed"),
        new(CompositionMatrix.DirectoryMutation, Case: "replaced-after-open", ExpectedCode: "source-changed"),
        new(CompositionMatrix.DirectoryMutation, Case: "resized-after-open", ExpectedCode: "source-changed"),
        new(CompositionMatrix.DirectoryMutation, Case: "retargeted-before-commit", ExpectedCode: "source-changed"),

        new(CompositionMatrix.ConflictOrdering, Case: "duplicate-fragment", ExpectedCode: "source-conflict"),
        new(CompositionMatrix.ConflictOrdering, Case: "conflicting-fragment", ExpectedCode: "source-conflict"),
        new(CompositionMatrix.ConflictOrdering, Case: "ordinal-order", ExpectedCode: "accepted"),
        new(CompositionMatrix.ConflictOrdering, Case: "locale-independent-order", ExpectedCode: "accepted"),

        new(CompositionMatrix.Cancellation, Case: "before-discovery", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "during-read", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "during-parser", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "during-normalization", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "during-validation", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "during-serialization", ExpectedCode: "cancelled"),
        new(CompositionMatrix.Cancellation, Case: "at-publication-commit", ExpectedCode: "cancelled"),

        new(CompositionMatrix.Smuggling, Case: "secret-material", ExpectedCode: "forbidden-authority"),
        new(CompositionMatrix.Smuggling, Case: "provider-coordinate", ExpectedCode: "forbidden-authority"),
        new(CompositionMatrix.Smuggling, Case: "application-data", ExpectedCode: "forbidden-authority"),
        new(CompositionMatrix.Smuggling, Case: "publication-evidence", ExpectedCode: "forbidden-authority"),
        new(CompositionMatrix.Smuggling, Case: "acceptance-evidence", ExpectedCode: "forbidden-authority"),
        new(CompositionMatrix.Smuggling, Case: "tenant-user-authority", ExpectedCode: "forbidden-authority"),

        new(CompositionMatrix.DeterministicParity, Case: "json", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "yaml", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "directory", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "byte-identity", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "digest-identity", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "coverage-identity", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "legal-identity", ExpectedCode: "accepted"),
        new(CompositionMatrix.DeterministicParity, Case: "diagnostic-identity", ExpectedCode: "accepted"),

        new(CompositionMatrix.ValueFreeFailure, Case: "closed-code", ExpectedCode: "accepted"),
        new(CompositionMatrix.ValueFreeFailure, Case: "no-source-path", ExpectedCode: "accepted"),
        new(CompositionMatrix.ValueFreeFailure, Case: "no-key-value", ExpectedCode: "accepted"),
        new(CompositionMatrix.ValueFreeFailure, Case: "no-exception-text", ExpectedCode: "accepted"),
        new(CompositionMatrix.ValueFreeFailure, Case: "no-provider-coordinate", ExpectedCode: "accepted"),
        new(CompositionMatrix.ValueFreeFailure, Case: "no-tenant-user-id", ExpectedCode: "accepted"),

        new(CompositionMatrix.ProfileAdmission, Case: "unknown-profile", ExpectedCode: "profile-disabled"),
        new(CompositionMatrix.ProfileAdmission, Case: "disabled-profile", ExpectedCode: "profile-disabled"),
        new(CompositionMatrix.ProfileAdmission, Case: "evidence-mismatch", ExpectedCode: "profile-disabled"),
        new(CompositionMatrix.ProfileAdmission, Case: "target-incompatible", ExpectedCode: "profile-disabled"),
        new(CompositionMatrix.ProfileAdmission, Case: "no-clamp", ExpectedCode: "profile-disabled"),
        new(CompositionMatrix.ProfileAdmission, Case: "no-fallback", ExpectedCode: "profile-disabled")
    ];

    internal static readonly CompositionWorstBreak WorstBreak = new()
    {
        Barrier = "publication-commit",
        DirectoryMutation = "retargeted-open-entry",
        ParserAttack = "alias-bomb-at-final-ceiling",
        ExpectedCode = "source-changed",
        ExpectedArtifacts = 0,
        UsesSleep = false,
        UsesPolling = false,
        UsesMockFilesystem = false
    };

    internal static CompositionVector[] For(CompositionMatrix matrix) =>
        Vectors.Where(vector => vector.Matrix == matrix).ToArray();

    internal static Type RequireCompiler()
    {
        Assembly assembly = Assembly.Load("Configurator.Core");
        return assembly.GetType(CompilerTypeName, throwOnError: false)
            ?? throw new InvalidOperationException(
                $"missing-approved-owner:{CompilerTypeName}");
    }
}

internal enum CompositionMatrix
{
    KeyShape,
    YamlGrammar,
    ScalarParity,
    DocumentShape,
    ParserCeilings,
    PathSafety,
    FilesystemIdentity,
    DirectoryMutation,
    ConflictOrdering,
    Cancellation,
    Smuggling,
    DeterministicParity,
    ValueFreeFailure,
    ProfileAdmission
}

internal sealed record CompositionLimit(string Name, int Value);

internal sealed record CompositionVector(
    CompositionMatrix Matrix,
    string Case,
    string ExpectedCode);

internal sealed record CompositionWorstBreak
{
    public required string Barrier { get; init; }
    public required string DirectoryMutation { get; init; }
    public required string ParserAttack { get; init; }
    public required string ExpectedCode { get; init; }
    public required int ExpectedArtifacts { get; init; }
    public required bool UsesSleep { get; init; }
    public required bool UsesPolling { get; init; }
    public required bool UsesMockFilesystem { get; init; }
}
