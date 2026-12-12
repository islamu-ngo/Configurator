namespace Configurator.Presentation.Intake;

using Configurator.Core.Definitions;

/// <summary>Describes a remote definition admission outcome without exposing transport content.</summary>
public abstract record DefinitionRemoteResult
{
    internal DefinitionRemoteResult() { }
}

public sealed record DefinitionRemoteSuccess(Definition Definition) : DefinitionRemoteResult;
public sealed record DefinitionRemoteInvalidUri : DefinitionRemoteResult;
public sealed record DefinitionRemoteBlockedHost : DefinitionRemoteResult;
public sealed record DefinitionRemotePayloadTooLarge : DefinitionRemoteResult;
public sealed record DefinitionRemoteNetworkError : DefinitionRemoteResult;
public sealed record DefinitionRemoteParseError : DefinitionRemoteResult;
