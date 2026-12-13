namespace Configurator.Desktop.Contracts;

using Configurator.Core.Definitions;

/// <summary>Describes a remote definition admission outcome without exposing transport content.</summary>
internal abstract record DefinitionRemoteResult
{
    internal DefinitionRemoteResult() { }
}

internal sealed record DefinitionRemoteSuccess(Definition Definition) : DefinitionRemoteResult;
internal sealed record DefinitionRemoteInvalidUri : DefinitionRemoteResult;
internal sealed record DefinitionRemoteBlockedHost : DefinitionRemoteResult;
internal sealed record DefinitionRemotePayloadTooLarge : DefinitionRemoteResult;
internal sealed record DefinitionRemoteNetworkError : DefinitionRemoteResult;
internal sealed record DefinitionRemoteParseError : DefinitionRemoteResult;
