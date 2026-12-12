namespace Configurator.Presentation.Tests;

using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core;
using Configurator.Core.Definitions;

internal sealed partial class PresentationModelTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(5);

    [Test]
    public async Task CompletionMessagesAreImmutableTypedAndValueFree()
    {
        Type message = typeof(OperationSettledMessage);
        Type generation = typeof(OperationGeneration);
        Type workspaceId = typeof(WorkspaceId);
        PropertyInfo[] properties = message.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        await Assert.That(message.IsSealed).IsTrue();
        await Assert.That(properties.All(property => property.SetMethod?.IsPublic != true)).IsTrue();
        await Assert.That(message.GetFields(BindingFlags.Public | BindingFlags.Instance)).IsEmpty();
        await Assert.That(properties.Select(property => property.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(["Generation", "OperationId", "SessionId", "Status", "WorkspaceId"]);
        await Assert.That(properties.Single(property => property.Name == "Generation").PropertyType)
            .IsEqualTo(generation);
        await Assert.That(properties.Single(property => property.Name == "WorkspaceId").PropertyType)
            .IsEqualTo(workspaceId);
        await Assert.That(properties.Any(property =>
            ForbiddenSensitiveName(property.Name) || MutableSecretCarrier(property.PropertyType))).IsFalse();
    }

    [Test]
    public async Task FormInputNotificationObservesAcceptedRevision()
    {
        using var form = new DefinitionFormModel(PublicDefinition().Preparation);
        var changed = new TaskCompletionSource<long>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        form.InputChanged += (_, _) => changed.TrySetResult(form.Snapshot().InputRevision);

        bool accepted = form.EditValue(["title"], "public-title");
        long revision = await changed.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(accepted).IsTrue();
        await Assert.That(revision).IsEqualTo(1);
        await Assert.That(form.Snapshot().Values["title"].GetString()).IsEqualTo("public-title");
    }

    [Test]
    public async Task AsyncCommandsRefreshEligibilityExecuteAndCancelThroughPublicBehavior()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "commands", operation);
        Guid operationId = Guid.CreateVersion7();
        IAsyncRelayCommand execute = workspace.ExecuteCommand;

        await Assert.That(workspace.ExecuteCommand.CanExecute(operationId)).IsTrue();
        await Assert.That(workspace.CancelCommand.CanExecute(null)).IsFalse();

        workspace.ExecuteCommand.Execute(operationId);
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspace.IsBusy).IsTrue();
        await Assert.That(workspace.ExecuteCommand.CanExecute(operationId)).IsFalse();
        await Assert.That(workspace.CancelCommand.CanExecute(null)).IsTrue();

        workspace.CancelCommand.Execute(null);
        await operation.Invocations[0].Cancelled.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        Task executionTask = execute.ExecutionTask!;
        await executionTask.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), ReadOnlyMemory<byte>.Empty);
        await workspace.WaitForPendingOperationsAsync().WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await Assert.That(workspace.IsBusy).IsFalse();
        await Assert.That(workspace.ExecuteCommand.CanExecute(operationId)).IsTrue();
        await Assert.That(workspace.CancelCommand.CanExecute(null)).IsFalse();
    }

    [Test]
    public async Task CoreResultAndReadOnlyMemoryProjectWithOwnedBytes()
    {
        using var session = new PresentationSession(new WeakReferenceMessenger());
        var operation = new ControlledPresentationOperation();
        using var workspace = CreateWorkspace(session, "core-projection", operation);
        object coreResult = CoreResult();
        byte[] backing = [2, 3, 5, 7, 11];
        ReadOnlyMemory<byte> bytes = new(backing, start: 1, length: 3);

        Task execution = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, coreResult, bytes);
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: coreResult)).IsTrue();
        await AssertOwnedMemory(actual: workspace.Output, expected: bytes).ConfigureAwait(continueOnCapturedContext: true);
    }

    [Test]
    public async Task GenerationTypeFlowsEndToEndWithoutPrimitiveIdentity()
    {
        Type generation = typeof(OperationGeneration);
        Type workspace = typeof(PresentationWorkspace);
        Type message = typeof(OperationSettledMessage);
        Type allocator = typeof(IOperationGenerationAllocator);

        await Assert.That(workspace.GetProperty("Generation")?.PropertyType).IsEqualTo(generation);
        await Assert.That(message.GetProperty("Generation")?.PropertyType).IsEqualTo(generation);
        MethodInfo allocate = allocator.GetMethod("TryAllocate")
            ?? throw new InvalidOperationException(
                "missing-approved-owner:IOperationGenerationAllocator.TryAllocate");
        await Assert.That(allocate.GetParameters().Any(parameter =>
            parameter.ParameterType == generation
            || parameter.ParameterType == generation.MakeByRefType())).IsTrue();
        await Assert.That(workspace.GetProperties().Any(property =>
            property.Name == "Generation" && property.PropertyType == typeof(long))).IsFalse();
    }

    [Test]
    public async Task WorkspaceIdentityIsNamedBoundedAndValidated()
    {
        int maximum = WorkspaceId.MaxLength;

        await Assert.That(maximum).IsGreaterThan(0);
        await Assert.That(maximum).IsLessThanOrEqualTo(256);
        await Assert.That(WorkspaceId.TryCreate("bounded-workspace", out WorkspaceId accepted)).IsTrue();
        await Assert.That(accepted.Value).IsEqualTo("bounded-workspace");
        await Assert.That(WorkspaceId.TryCreate(string.Empty, out _)).IsFalse();
        await Assert.That(WorkspaceId.TryCreate("   ", out _)).IsFalse();
        await Assert.That(WorkspaceId.TryCreate(new string('w', maximum + 1), out _)).IsFalse();
    }

    [Test]
    public async Task DynamicCanaryAppearsOnlyAsExplicitlyAcceptedPublicEditValue()
    {
        using var form = new DefinitionFormModel(PublicDefinition().Preparation);
        string canary = $"{Guid.CreateVersion7():N}-{Guid.NewGuid():N}";
        await Assert.That(form.EditValue(["title"], canary)).IsTrue();
        await Assert.That(form.Snapshot().Values["title"].GetString()).IsEqualTo(canary);
        form.SetDiscovery(canary);
        await Assert.That(form.Projection.Matches).IsEmpty();
        await Assert.That(form.EditValue(["title"], new string('x', 65_537))).IsFalse();
        await Assert.That(form.InputDiagnostics.Count).IsEqualTo(1);
        await Assert.That(form.InputDiagnostics[0].Code).IsEqualTo("answer-budget-exceeded");
        await Assert.That(form.InputDiagnostics[0].ToString()).DoesNotContain(canary);
        await Assert.That(form.ToString()).DoesNotContain(canary);
        await Assert.That(System.Text.Json.JsonSerializer.Serialize(form.SecretOperation)).DoesNotContain(canary);
        await Assert.That(System.Text.Json.JsonSerializer.Serialize(form.GetSecretValidation(["title"]))).DoesNotContain(canary);
    }

    private static async Task AssertInvalidAllocationTerminates(
        long invalid)
    {
        using var session = new PresentationSession(new WeakReferenceMessenger(),
            new ControlledGenerationAllocator(41, invalid));
        var operation = new ControlledPresentationOperation(2);
        using var workspace = CreateWorkspace(session, $"invalid-{invalid}", operation);
        Task first = workspace.ExecuteAsync(Guid.CreateVersion7());
        await operation.Invocations[0].Started.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        operation.Complete(0, CoreResult(), ReadOnlyMemory<byte>.Empty);
        await first.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await workspace.ExecuteAsync(Guid.CreateVersion7()).WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(workspace.Generation.Value).IsEqualTo(41);
        await Assert.That(workspace.IsTerminated).IsTrue();
        await Assert.That(operation.Invocations[1].Started.Task.IsCompleted).IsFalse();
    }

    private static (TaskCompletionSource<EventArgs> Signal, IDisposable Subscription)
        OrderedInvalidationSignal(
            PresentationWorkspace workspace,
            ControlledPresentationInvocation invocation)
    {
        var signal = new TaskCompletionSource<EventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        IDisposable subscription = SubscribeInvalidated(workspace, args =>
        {
            if (invocation.Cancelled.Task.IsCompleted)
                signal.TrySetException(new InvalidOperationException(
                    "invalidation-after-cancellation"));
            else
                signal.TrySetResult(args);
        });
        return (signal, subscription);
    }

    private static PresentationWorkspace CreateWorkspace(PresentationSession session,
        string id, IPresentationOperation operation)
    {
        if (!WorkspaceId.TryCreate(id, out WorkspaceId workspaceId))
            throw new InvalidOperationException("invalid-test-workspace");
        return session.CreateWorkspace(workspaceId, operation);
    }

    private static CallbackSubscription SubscribeInvalidated(PresentationWorkspace workspace,
        Action<OperationInvalidatedEventArgs> observer)
    {
        EventHandler<OperationInvalidatedEventArgs> handler = (_, args) => observer(args);
        workspace.Invalidated += handler;
        return new CallbackSubscription(() => workspace.Invalidated -= handler);
    }

    private static Definition PublicDefinition() => DefinitionCodec.ParseJson("""
        {"schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"eba722b7-f132-444b-8c44-21cece008ca7","revision":1,
         "project":{"id":"example","publisher":"example","name":"Example"},"applicationVersions":["1"],
         "entryPoints":["setup"],"locales":["en"],
         "configuration":{"type":"object","additionalProperties":false,"x-configurator":{"sensitivity":"public"},
           "properties":{"title":{"type":"string","title":"Title","x-configurator":{"sensitivity":"public","detail":"standard"}}}},
         "artifacts":[{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"process",
           "projection":{"op":"object","members":{"title":{"op":"copy","reference":{"scope":"root","path":"/title"}}}}}],
         "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"]}
        """u8.ToArray());

    private static async Task AssertValueFreeSignal(EventArgs signal)
    {
        await Assert.That(signal.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Any(property => property.PropertyType == typeof(string)
                || property.PropertyType == typeof(byte[])
                || property.PropertyType == typeof(ReadOnlyMemory<byte>))).IsFalse();
        await Assert.That(signal.ToString()).DoesNotContain("=");
    }

    private static async Task AssertOwnedMemory(
        ReadOnlyMemory<byte> actual,
        ReadOnlyMemory<byte> expected)
    {
        bool actualArray = MemoryMarshal.TryGetArray(actual, out ArraySegment<byte> actualSegment);
        bool expectedArray = MemoryMarshal.TryGetArray(expected, out ArraySegment<byte> expectedSegment);
        await Assert.That(actualArray).IsTrue();
        await Assert.That(expectedArray).IsTrue();
        await Assert.That(ReferenceEquals(objA: actualSegment.Array, objB: expectedSegment.Array)).IsFalse();
        await Assert.That(actual.Span.SequenceEqual(expected.Span)).IsTrue();
    }

    private static object CoreResult() => new();

    private static bool ForbiddenSensitiveName(string name) =>
        name.Contains("Secret", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Password", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Credential", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Token", StringComparison.OrdinalIgnoreCase)
        || name.Contains("ApiKey", StringComparison.OrdinalIgnoreCase)
        || name.Contains("ConnectionString", StringComparison.OrdinalIgnoreCase);

    private static bool MutableSecretCarrier(Type type)
    {
        if (type == typeof(char[]) || type == typeof(byte[])
            || type == typeof(Memory<char>) || type == typeof(Memory<byte>))
            return true;
        if (!type.IsGenericType)
            return false;
        Type definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>)
            || definition == typeof(IList<>)
            || definition == typeof(ICollection<>);
    }
}
