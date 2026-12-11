namespace Configurator.Core.Composition;

using Configurator.Core;

internal sealed record CompositionScaleTelemetry
{
    public required CompositionSourceKind SourceKind { get; init; }
    public required CompositionScaleProfileId Profile { get; init; }
    public required CompositionScaleOutcome Outcome { get; init; }
    public required int AggregateBytes { get; init; }
    public required int Nodes { get; init; }
    public required int Files { get; init; }
    public required long DurationMicroseconds { get; init; }
}
