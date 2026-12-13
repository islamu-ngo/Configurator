namespace Configurator.Core.Definitions;

using Configurator.Core.Composition;

/// <summary>One combined traversal budget, independent of parser admission and display paging.</summary>
internal sealed class DefinitionImportWork(CancellationToken cancellationToken,
    Func<CancellationToken, ValueTask>? cooperativeYield = null)
{
    private const int YieldQuantum = 1024;
    internal CancellationToken CancellationToken => cancellationToken;
    internal Func<CancellationToken, ValueTask>? CooperativeYield => cooperativeYield;
    internal int Units { get; private set; }
    internal int InverseNodes { get; private set; }
    internal int ValidationNodes { get; private set; }

    internal void Visit() => ChargeVisit();

    internal void Inverse()
    {
        ChargeVisit();
        ChargeInverseNode();
    }

    internal void Validation()
    {
        ChargeVisit();
        ChargeValidationNode();
    }

    internal async ValueTask VisitAsync()
    {
        ChargeVisit();
        if (cooperativeYield is not null && Units % YieldQuantum == 0)
        {
            await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
    internal async ValueTask InverseAsync()
    {
        await VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        ChargeInverseNode();
    }
    internal async ValueTask ValidationAsync()
    {
        await VisitAsync().ConfigureAwait(continueOnCapturedContext: false);
        ChargeValidationNode();
        // Validation resolves paths, dependencies and constraints in addition to visiting each node.
        if (cooperativeYield is not null && ValidationNodes % 256 == 0)
        {
            await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private void ChargeVisit()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Units == CompositionLimits.DefaultParserEvents)
            throw new DefinitionException(DefinitionDiagnosticCodes.AssessmentLimit);
        Units++;
    }

    private void ChargeInverseNode()
    {
        if (InverseNodes == CompositionLimits.DefaultNormalizedNodes)
            throw new DefinitionException(DefinitionDiagnosticCodes.AssessmentLimit);
        InverseNodes++;
    }

    private void ChargeValidationNode()
    {
        if (ValidationNodes == CompositionLimits.DefaultNormalizedNodes)
            throw new DefinitionException(DefinitionDiagnosticCodes.AssessmentLimit);
        ValidationNodes++;
    }
}

/// <summary>Cooperative scheduling gate for preparation stages; never imposes import-specific limit exceptions.</summary>
internal sealed class CooperativeYieldGate(
    Func<CancellationToken, ValueTask> cooperativeYield,
    int quantum = 256,
    CancellationToken cancellationToken = default)
{
    private int _steps;

    internal CancellationToken CancellationToken => cancellationToken;

    internal ValueTask StepAsync()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++_steps % quantum != 0) return ValueTask.CompletedTask;
        return YieldStageAsync();
    }

    internal async ValueTask YieldStageAsync()
    {
        cancellationToken.ThrowIfCancellationRequested();
        await cooperativeYield(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
        cancellationToken.ThrowIfCancellationRequested();
    }
}
