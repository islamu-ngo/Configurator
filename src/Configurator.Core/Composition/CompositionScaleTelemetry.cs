namespace Configurator.Core.Composition;

using Configurator.Core;

internal sealed record CompositionScaleTelemetry(
    CompositionSourceKind SourceKind,
    CompositionScaleProfileId Profile,
    CompositionScaleOutcome Outcome,
    int AggregateBytes,
    int Nodes,
    int Files,
    long DurationMicroseconds);
