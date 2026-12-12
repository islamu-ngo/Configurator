namespace Configurator.Core.Tests.Definitions;

using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

internal sealed partial class DefinitionPreparationSessionTests
{
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task CooperativePreparationCancellationHaltsMidWorkAndPublishesNothing(int suspendAt)
    {
        (Definition definition, AnswerSnapshot answers) = BuildWideNestedFixture(512);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int yields = 0;
        using var cancellation = new CancellationTokenSource();

        Task<DefinitionPreparationResult> pending = DefinitionPreparationSession.PrepareActiveAsync(
            definition.Preparation, answers, Yield, cancellation.Token).AsTask();

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(continueOnCapturedContext: false);
        await Assert.That(pending.IsCompleted).IsFalse();

        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: false);
        release.SetResult();

        await Assert.That(async () =>
        {
            using DefinitionPreparationResult result = await pending.ConfigureAwait(continueOnCapturedContext: false);
        }).Throws<OperationCanceledException>();

        ValueTask Yield(CancellationToken _)
        {
            if (++yields != suspendAt) return ValueTask.CompletedTask;
            entered.TrySetResult();
            return new(release.Task);
        }
    }

    [Test]
    public async Task PreCancelledPreparationNeverInvokesCooperativeYield()
    {
        (Definition definition, AnswerSnapshot answers) = BuildWideNestedFixture(32);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: false);
        int yields = 0;

        await Assert.That(async () =>
        {
            using DefinitionPreparationResult result = await DefinitionPreparationSession.PrepareActiveAsync(
                definition.Preparation, answers, Yield, cancellation.Token).ConfigureAwait(continueOnCapturedContext: false);
        }).Throws<OperationCanceledException>();

        await Assert.That(yields).IsEqualTo(0);

        ValueTask Yield(CancellationToken token)
        {
            yields++;
            token.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
    }
}
