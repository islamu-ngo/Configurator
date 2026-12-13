namespace Configurator.Presentation.Tests;

using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core;

internal sealed partial class PresentationModelTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DisplayChangesPreserveCurrentOutputAndRetiredWorkCannotEraseReplacement(bool revokeConsent)
    {
        using var form = new DefinitionFormModel(PublicDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation(3);
        using var workspace = CreateWorkspace(session, "form-replacement", operation);
        form.InputChanged += (_, _) => { workspace.Deactivate(); workspace.Activate(); };
        workspace.Activate();
        Task first = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> accepted = operation.Complete(0, CoreResult(), new byte[] { 4 });
        await first.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        form.SetDiscovery("title");
        await Assert.That(workspace.Output.Span.SequenceEqual(new byte[] { 4 })).IsTrue();
        Task stale = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        if (revokeConsent)
        {
            form.SetSecretEntryEnabled(enabled: false);
            form.SetSecretEntryEnabled(enabled: true);
        }
        else
            await Assert.That(form.EditValue(["title"], "replacement")).IsTrue();
        await operation.Invocations[1].Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(accepted.Span[0]).IsEqualTo((byte)0);
        Task current = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[2].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        object installed = CoreResult();
        operation.Complete(2, installed, new byte[] { 9 });
        await current.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        ReadOnlyMemory<byte> retired = operation.Complete(1, CoreResult(), new byte[] { 7 });
        await stale.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await workspace.WaitForPendingOperationsAsync().WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(retired.Span[0]).IsEqualTo((byte)0);
        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: installed)).IsTrue();
        await Assert.That(workspace.Output.Span.SequenceEqual(new byte[] { 9 })).IsTrue();
    }

    [Test]
    public async Task WorkspaceOwnsAndClearsAcceptedReplacedAndDiscardedOutput()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation(3);
        using var workspace = CreateWorkspace(session, "private-output", operation);
        byte[] caller = [11, 22, 33];
        Task first = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> accepted = operation.Complete(0, CoreResult(), caller);
        await first.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        caller[0] = 99;
        await Assert.That(accepted.Span.SequenceEqual(new byte[] { 11, 22, 33 })).IsTrue();

        Task second = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> replacement = operation.Complete(1, CoreResult(), new byte[] { 44, 55 });
        await second.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(accepted.Span.SequenceEqual(new byte[] { 0, 0, 0 })).IsTrue();
        await Assert.That(replacement.Span.SequenceEqual(new byte[] { 44, 55 })).IsTrue();

        Task third = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[2].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.CompletionDiscarded += (_, _) => discarded.TrySetResult();
        workspace.Cancel();
        ReadOnlyMemory<byte> late = operation.Complete(2, CoreResult(), new byte[] { 66, 77 });
        await third.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await discarded.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(late.Span.SequenceEqual(new byte[] { 0, 0 })).IsTrue();
        await Assert.That(replacement.Span.SequenceEqual(new byte[] { 44, 55 })).IsTrue();

        workspace.Deactivate();
        await Assert.That(replacement.Span.SequenceEqual(new byte[] { 0, 0 })).IsTrue();
    }

    [Test]
    public async Task SessionsOwnDistinctMessengersAndNeverCrossTalk()
    {
        var firstMessenger = new WeakReferenceMessenger();
        var secondMessenger = new WeakReferenceMessenger();
        using var first = new PresentationSession(firstMessenger);
        using var second = new PresentationSession(secondMessenger);
        var firstMessages = new List<OperationSettledMessage>();
        var secondMessages = new List<OperationSettledMessage>();
        firstMessenger.Register<OperationSettledMessage>(firstMessages, (_, message) => firstMessages.Add(message));
        secondMessenger.Register<OperationSettledMessage>(secondMessages, (_, message) => secondMessages.Add(message));
        var operation = new ControlledPresentationOperation();
        using var firstSender = CreateWorkspace(first, "first-sender", operation);

        Task execution = firstSender.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), ReadOnlyMemory<byte>.Empty);
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ReferenceEquals(objA: firstMessenger, objB: secondMessenger)).IsFalse();
        await Assert.That(first.SessionId == second.SessionId).IsFalse();
        await Assert.That(firstMessages.Count).IsEqualTo(1);
        await Assert.That(firstMessages[0].SessionId).IsEqualTo(first.SessionId);
        await Assert.That(secondMessages).IsEmpty();
    }

    [Test]
    public async Task OnlyAcceptedCompletionPublishesTypedDelivery()
    {
        var messenger = new WeakReferenceMessenger();
        using var session = new PresentationSession(messenger);
        var messages = new List<OperationSettledMessage>();
        messenger.Register<OperationSettledMessage>(messages, (_, message) => messages.Add(message));
        var operation = new ControlledPresentationOperation(2);
        using var workspace = CreateWorkspace(session, "sender", operation);
        Guid operationId = Guid.CreateVersion7();
        Task stale = workspace.ExecuteAsync(operationId);
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        Task current = workspace.ExecuteAsync(operationId);
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.CompletionDiscarded += (_, _) => discarded.TrySetResult();
        operation.Complete(0, CoreResult(), new byte[] { 1 });
        await stale.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await discarded.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(messages).IsEmpty();
        operation.Complete(1, CoreResult(), new byte[] { 2 });
        await current.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(messages.Count).IsEqualTo(1);
        await Assert.That(messages[0].OperationId).IsEqualTo(operationId);
        await Assert.That(messages[0].Generation).IsEqualTo(new OperationGeneration(2));
        await Assert.That(messages[0].WorkspaceId).IsEqualTo(workspace.WorkspaceId);
        await Assert.That(messages[0].Status).IsEqualTo(OperationStatus.Succeeded);
    }

    [Test]
    public async Task CancellationWinsOnlyAfterValueFreeInvalidationAndLateCompletionIsDiscarded()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "cancel-wins", operation);
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        ControlledPresentationInvocation invocation = operation.Invocations[0];
        await invocation.Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var invalidated = new TaskCompletionSource<EventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = SubscribeInvalidated(workspace, args =>
        {
            if (invocation.Cancelled.Task.IsCompleted)
                invalidated.TrySetException(new InvalidOperationException(
                    "invalidation-after-cancellation"));
            else
                invalidated.TrySetResult(args);
        });

        workspace.Cancel();
        EventArgs signal = await invalidated.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await invocation.Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), new byte[] { 3 });
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await AssertValueFreeSignal(signal).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspace.IsBusy).IsFalse();
        await Assert.That(workspace.Result).IsNull();
        await Assert.That(workspace.Output).IsEmpty();
    }

    [Test]
    public async Task SettlementWinsBeforeLaterCancellationAndRetainsOwnedOutcome()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "settlement-wins", operation);
        object result = CoreResult();
        byte[] buffer = [5, 8, 13, 21];
        ReadOnlyMemory<byte> region = new(buffer, start: 1, length: 2);
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        ControlledPresentationInvocation invocation = operation.Invocations[0];
        await invocation.Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, result, region);
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var invalidated = new TaskCompletionSource<EventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = SubscribeInvalidated(workspace,
            args => invalidated.TrySetResult(args));

        workspace.Cancel();
        await invalidated.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(invocation.Cancelled.Task.IsCompleted).IsFalse();
        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: result)).IsTrue();
        await AssertOwnedMemory(actual: workspace.Output, expected: region).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task ReplacementInvalidatesBeforeCancellingRetainedOperation()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation(2);
        using var workspace = CreateWorkspace(session, "replacement", operation);
        Task stale = workspace.ExecuteAsync(Guid.CreateVersion7());
        ControlledPresentationInvocation first = operation.Invocations[0];
        await first.Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var invalidated = OrderedInvalidationSignal(workspace, first);

        Task current = workspace.ExecuteAsync(Guid.CreateVersion7());
        await invalidated.Signal.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await first.Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), new byte[] { 1 });
        await stale.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(1, CoreResult(), new byte[] { 2 });
        await current.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(workspace.Generation.Value).IsEqualTo(2);
        invalidated.Subscription.Dispose();
    }

    [Test]
    public async Task DeactivationInvalidatesBeforeCancellationAndDeniesLateOutput()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "deactivation", operation);
        workspace.Activate();
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        ControlledPresentationInvocation invocation = operation.Invocations[0];
        await invocation.Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var invalidated = OrderedInvalidationSignal(workspace, invocation);

        workspace.Deactivate();
        await invalidated.Signal.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await invocation.Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), ReadOnlyMemory<byte>.Empty);
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await workspace.WaitForPendingOperationsAsync().WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspace.IsActive).IsFalse();
        await Assert.That(workspace.Result).IsNull();
        await Assert.That(workspace.Output).IsEmpty();
        invalidated.Subscription.Dispose();
    }

    [Test]
    public async Task DisposalInvalidatesBeforeCancellationAndIsIdempotent()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "disposal", operation);
        workspace.Activate();
        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        ControlledPresentationInvocation invocation = operation.Invocations[0];
        await invocation.Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        var invalidated = OrderedInvalidationSignal(workspace, invocation);

        workspace.Dispose();
        await invalidated.Signal.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await invocation.Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), new byte[] { 5 });
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        workspace.Dispose();

        await Assert.That(workspace.Result).IsNull();
        await Assert.That(workspace.IsActive).IsFalse();
        invalidated.Subscription.Dispose();
    }

    [Test]
    public async Task DuplicateSettlementsRaceAtBarrierAndCommitPublishRefreshDiscardExactlyOnce()
    {
        var messenger = new WeakReferenceMessenger();
        using var session = new PresentationSession(messenger);
        var operation = new ControlledPresentationOperation(2);
        using var workspace = CreateWorkspace(session, "settlement-race", operation);
        var messages = new List<OperationSettledMessage>();
        messenger.Register<OperationSettledMessage>(messages, (_, message) => messages.Add(message));
        Guid operationId = Guid.CreateVersion7();
        Task staleExecution = workspace.ExecuteAsync(operationId);
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        Task currentExecution = workspace.ExecuteAsync(operationId);
        await operation.Invocations[0].Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        object staleResult = CoreResult();
        object currentResult = CoreResult();
        int resultRefreshes = 0;
        int commandRefreshes = 0;
        int discards = 0;
        var discarded = new TaskCompletionSource<EventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler propertyHandler = (_, args) =>
        {
            if (args.PropertyName == "Result")
                Interlocked.Increment(ref resultRefreshes);
        };
        workspace.PropertyChanged += propertyHandler;
        EventHandler commandHandler = (_, _) => Interlocked.Increment(ref commandRefreshes);
        workspace.ExecuteCommand.CanExecuteChanged += commandHandler;
        workspace.CompletionDiscarded += (_, args) =>
        {
            Interlocked.Increment(ref discards);
            discarded.TrySetResult(args);
        };
        using var barrier = new Barrier(2);

        Task[] contenders =
        [
            Task.Run(() =>
            {
                if (!barrier.SignalAndWait(SignalTimeout))
                    throw new TimeoutException("settlement-barrier-timeout");
                operation.Complete(0, staleResult, new byte[] { 3 });
            }),
            Task.Run(() =>
            {
                if (!barrier.SignalAndWait(SignalTimeout))
                    throw new TimeoutException("settlement-barrier-timeout");
                operation.Complete(1, currentResult, new byte[] { 7 });
            })
        ];
        await Task.WhenAll(contenders).WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Task.WhenAll(staleExecution, currentExecution).WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        EventArgs discard = await discarded.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: currentResult)).IsTrue();
        await Assert.That(messages.Count).IsEqualTo(1);
        await Assert.That(resultRefreshes).IsEqualTo(1);
        await Assert.That(commandRefreshes).IsEqualTo(1);
        await Assert.That(discards).IsEqualTo(1);
        await AssertValueFreeSignal(discard).ConfigureAwait(continueOnCapturedContext: true);
        workspace.ExecuteCommand.CanExecuteChanged -= commandHandler;
        workspace.PropertyChanged -= propertyHandler;
    }

    [Test]
    public async Task BoundedAllocatorReachesFinalGenerationThenTerminatesRetainedCompletion()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger(),
            new ControlledGenerationAllocator(long.MaxValue - 1, long.MaxValue, null));
        var operation = new ControlledPresentationOperation(3);
        using var workspace = CreateWorkspace(session, "exhaustion", operation);
        Task penultimate = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        Task retainedFinal = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Invocations[1].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), new byte[] { 1 });
        await penultimate.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        Guid sessionId = session.SessionId;

        Task terminated = workspace.ExecuteAsync(Guid.CreateVersion7());
        await terminated.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await operation.Invocations[1].Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(1, CoreResult(), new byte[] { 9 });
        await retainedFinal.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(workspace.Generation.Value).IsEqualTo(long.MaxValue);
        await Assert.That(workspace.IsTerminated).IsTrue();
        await Assert.That(session.IsTerminated).IsTrue();
        await Assert.That(session.SessionId).IsEqualTo(sessionId);
        await Assert.That(operation.Invocations[2].Started.Task.IsCompleted).IsFalse();
        await Assert.That(workspace.Result).IsNull();
        await Assert.That(workspace.Output).IsEmpty();
    }

    [Test]
    public async Task AllocatorDuplicateOrDecreaseTerminatesInsteadOfWrappingOrReseeding()
    {
        await AssertInvalidAllocationTerminates(41).ConfigureAwait(continueOnCapturedContext: true);
        await AssertInvalidAllocationTerminates(40).ConfigureAwait(continueOnCapturedContext: true);
    }
}
