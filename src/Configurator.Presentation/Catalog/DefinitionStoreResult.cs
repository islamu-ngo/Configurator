namespace Configurator.Presentation.Store;

using Configurator.Core.Definitions;

/// <summary>Outcome of opening one explicitly selected store revision.</summary>
public abstract record DefinitionStoreResult
{
    internal DefinitionStoreResult() { }
}

public sealed record DefinitionStoreSuccess(Definition Definition) : DefinitionStoreResult;
public sealed record DefinitionStoreProjectNotFound : DefinitionStoreResult;
public sealed record DefinitionStoreRevisionNotFound : DefinitionStoreResult;
public sealed record DefinitionStoreSnapshotMismatch : DefinitionStoreResult;
public sealed record DefinitionStoreCorruptAsset : DefinitionStoreResult;

/// <summary>Value-safe catalogue admission failure.</summary>
public sealed class DefinitionStoreException : Exception
{
    private DefinitionStoreException() : this("store-index-invalid") { }
    public DefinitionStoreException(string code) : this(code, innerException: null) { }
    private DefinitionStoreException(string code, Exception? innerException) : base(code, innerException) => Code = code;

    public string Code { get; }
}
