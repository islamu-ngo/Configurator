namespace Configurator.Presentation.Tests;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;

internal sealed class DefinitionPreparedAdoptionTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task NeverStartedAdoptionClearsItsOwnedBytesAndCannotExecute()
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption operation = Stage(artifact, out ReadOnlyMemory<byte> owned);
        await Assert.That(owned.Span.SequenceEqual("""{"name":"sample"}"""u8)).IsTrue();

        operation.Dispose();
        operation.Dispose();

        await Assert.That(owned.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(async () => { await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true); }).Throws<ObjectDisposedException>();
        await Assert.That(artifact.Bytes.Span.SequenceEqual("""{"name":"sample"}"""u8)).IsTrue();
    }

    [Test]
    public async Task CancellationBeforeStartRetiresTheStagedCopy()
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption operation = Stage(artifact, out ReadOnlyMemory<byte> owned);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(async () => { await operation.ExecuteAsync(cancellation.Token).ConfigureAwait(continueOnCapturedContext: true); }).Throws<OperationCanceledException>();
        await Assert.That(owned.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task AdoptionTransfersOnceAndOperationDisposalCannotClearWorkspaceOutput()
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption operation = DefinitionPresentationOperation.Adopt(artifact);
        artifact.Dispose();
        using PresentationOutcome outcome = await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> transferred = outcome.Output;
        operation.Dispose();

        await Assert.That(transferred.Span.SequenceEqual("""{"name":"sample"}"""u8)).IsTrue();
        await Assert.That(async () => { await operation.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true); }).Throws<ObjectDisposedException>();
        outcome.Dispose();
        await Assert.That(transferred.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    [Arguments("cancel")]
    [Arguments("deactivate")]
    [Arguments("dispose")]
    public async Task LateAdoptedOutcomeCannotSurviveWorkspaceInvalidation(string invalidation)
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption adoption = DefinitionPresentationOperation.Adopt(artifact);
        using PresentationOutcome outcome = await adoption.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> capturedBeforeRelease = outcome.Output;
        var release = new TaskCompletionSource<PresentationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new PresentationSession(new WeakReferenceMessenger());
        WorkspaceId.TryCreate("prepared-late", out var id);
        using PresentationWorkspace workspace = session.CreateWorkspace(id, new HeldOperation(release.Task));
        workspace.CompletionDiscarded += (_, _) => discarded.TrySetResult();
        workspace.Activate();
        Task execution = workspace.ExecuteAsync(Guid.NewGuid());

        if (invalidation == "cancel") workspace.Cancel();
        else if (invalidation == "deactivate") workspace.Deactivate();
        else workspace.Dispose();
        await execution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        release.SetResult(outcome);
        await discarded.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await workspace.WaitForPendingOperationsAsync().WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(workspace.Output.IsEmpty).IsTrue();
        await Assert.That(workspace.Result).IsNull();
        await Assert.That(capturedBeforeRelease.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task ReplacementGenerationRejectsAnOlderAdoptedOutcome()
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption first = DefinitionPresentationOperation.Adopt(artifact);
        using DefinitionPreparedAdoption second = DefinitionPresentationOperation.Adopt(artifact);
        using PresentationOutcome old = await first.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        using PresentationOutcome current = await second.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        ReadOnlyMemory<byte> oldBytes = old.Output;
        ReadOnlyMemory<byte> currentBytes = current.Output;
        var release = new TaskCompletionSource<PresentationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new PresentationSession(new WeakReferenceMessenger());
        WorkspaceId.TryCreate("prepared-replacement", out var id);
        using PresentationWorkspace workspace = session.CreateWorkspace(id, new ReplacingOperation(release.Task, current));
        workspace.CompletionDiscarded += (_, _) => discarded.TrySetResult();
        Task previousExecution = workspace.ExecuteAsync(Guid.NewGuid());
        await workspace.ExecuteAsync(Guid.NewGuid()).WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        release.SetResult(old);
        await previousExecution.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await discarded.Task.WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);
        await workspace.WaitForPendingOperationsAsync().WaitAsync(SignalTimeout).ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(ReferenceEquals(objA: workspace.Result, objB: current.CoreResult)).IsTrue();
        await Assert.That(workspace.Output.Span.SequenceEqual("""{"name":"sample"}"""u8)).IsTrue();
        await Assert.That(oldBytes.ToArray().All(value => value == 0)).IsTrue();
        workspace.Dispose();
        await Assert.That(currentBytes.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task OneMeasuredCompositionSuppliesAnIndependentAdoptedCopy()
    {
        using var activity = new Activity(nameof(OneMeasuredCompositionSuppliesAnIndependentAdoptedCopy));
        activity.Start();
        using var measurement = new PreparationMeasurement(activity);
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption adoption = DefinitionPresentationOperation.Adopt(artifact);
        artifact.Dispose();
        using PresentationOutcome outcome = await adoption.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        var metadata = (DefinitionPreparationMetadata)outcome.CoreResult;

        await Assert.That(outcome.Output.Span.SequenceEqual("""{"name":"sample"}"""u8)).IsTrue();
        await Assert.That(metadata.InputRevision).IsEqualTo(7L);
        await Assert.That(metadata.Digest!.Value.Value)
            .IsEqualTo("976cd2d13306ef7b411425368f511318aed70ea05278b4e7559099f7820eaf1b");
        await Assert.That(measurement.Events.Count(item => item == "ArtifactComposed")).IsEqualTo(1);
        await Assert.That(measurement.Events.Count(item => item == "ValidationCompleted")).IsEqualTo(1);
    }

    [Test]
    public async Task RejectedWorkspaceCreationLeavesStagedOwnersResponsibleForCleanup()
    {
        using DefinitionArtifact artifact = Prepare();
        using DefinitionPreparedAdoption first = Stage(artifact, out ReadOnlyMemory<byte> firstBytes);
        using DefinitionPreparedAdoption second = Stage(artifact, out ReadOnlyMemory<byte> secondBytes);
        using var session = new PresentationSession(new WeakReferenceMessenger());
        session.Dispose();
        WorkspaceId.TryCreate("rejected-adoption", out var id);
        try
        {
            await Assert.That(() =>
            {
                using PresentationWorkspace workspace = session.CreateWorkspace(id, first);
            }).Throws<ObjectDisposedException>();
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }
        await Assert.That(firstBytes.ToArray().All(value => value == 0)).IsTrue();
        await Assert.That(secondBytes.ToArray().All(value => value == 0)).IsTrue();
    }

    [Test]
    public async Task DraftAdoptionSnapshotsOnlyItsOwnCompletionLocations()
    {
        Definition definition = Definition(secret: true);
        using DefinitionDraftArtifactResult result = DefinitionDraftArtifactComposer.Compose(definition.Preparation, "config",
            new AnswerSnapshot(9, new Dictionary<string, JsonElement>()));
        var completions = new List<DefinitionDraftCompletion>(result.Completions)
        {
            new(ArtifactId: "another", FieldPath: "unrelated", OutputPath: "/unrelated")
        };
        using DefinitionPreparedAdoption adoption = DefinitionPresentationOperation.Adopt(result.Artifact!, completions);
        completions.Clear();
        result.Dispose();
        using PresentationOutcome outcome = await adoption.ExecuteAsync(CancellationToken.None).ConfigureAwait(continueOnCapturedContext: true);
        var metadata = (DefinitionPreparationMetadata)outcome.CoreResult;

        await Assert.That(metadata.Succeeded).IsTrue();
        await Assert.That(metadata.IsDraft).IsTrue();
        await Assert.That(metadata.InputRevision).IsEqualTo(9L);
        await Assert.That(metadata.Completions.Single()).IsEqualTo(new DefinitionDraftCompletion(ArtifactId: "config", FieldPath: "/name", OutputPath: "/name"));
        await Assert.That(outcome.Output.Span.SequenceEqual("""{"name":""}"""u8)).IsTrue();
        await Assert.That(metadata.Digest!.Value.Value)
            .IsEqualTo("1390696a77e5d6f4375e9b36450c26bb67e99662fcd31b71cecd8ceda332040e");
    }

    private static DefinitionPreparedAdoption Stage(DefinitionArtifact artifact, out ReadOnlyMemory<byte> bytes)
    {
        PresentationOutcome prepared = DefinitionPresentationOperation.SnapshotPreparedOutput(artifact, null);
        bytes = prepared.Output;
        return new DefinitionPreparedAdoption(prepared);
    }

    private static DefinitionArtifact Prepare()
    {
        Definition definition = Definition();
        var answers = new AnswerSnapshot(7, new Dictionary<string, JsonElement>
        {
            ["name"] = JsonSerializer.SerializeToElement("sample")
        });
        return DefinitionArtifactComposer.Compose(definition.Preparation, "config", answers).Artifact!;
    }

    private static Definition Definition(bool secret = false) => DefinitionCodec.ParseJson(
        Encoding.UTF8.GetBytes("""
            {"schemaVersion":"0.0.1","profile":"bounded-v0.0.1","familyId":"e201806e-18ec-40ee-8540-f5d1fa742ce1","revision":1,
             "project":{"id":"example.service","publisher":"example","name":"Example"},
             "applicationVersions":["1.0"],"entryPoints":["setup"],"locales":["en"],
             "configuration":{"type":"object","additionalProperties":false,"required":["name"],
               "x-configurator":{"sensitivity":"public"},"properties":{
                 "name":{"type":"string","title":"Name",
                   "x-configurator":{"sensitivity":"secret","detail":"standard"}}}},
             "artifacts":[{"id":"config","format":"json","fileName":"config.json","targetUpdateMode":"create","restartRequirement":"none",
               "projection":{"op":"object","members":{"name":{"op":"copy","reference":{"scope":"root","path":"/name"}}}}}],
             "requiredCapabilities":["projection.copy","projection.object","schema.object","schema.string"]}
            """.Replace(oldValue: "\"sensitivity\":\"secret\"", newValue: secret ? "\"sensitivity\":\"secret\"" : "\"sensitivity\":\"public\"",
                StringComparison.Ordinal)));

    private sealed class HeldOperation(Task<PresentationOutcome> pending) : IPresentationOperation
    {
        public Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken) => pending;
    }

    private sealed class ReplacingOperation(Task<PresentationOutcome> first, PresentationOutcome replacement)
        : IPresentationOperation
    {
        private bool _started;
        public Task<PresentationOutcome> ExecuteAsync(CancellationToken cancellationToken)
        {
            if (_started) return Task.FromResult(replacement);
            _started = true;
            return first;
        }
    }

    private sealed class PreparationMeasurement : IDisposable
    {
        private readonly Activity _activity;
        private readonly ActivityListener _listener;
        public PreparationMeasurement(Activity activity)
        {
            _activity = activity;
            _listener = new()
            {
                ShouldListenTo = source => source.Name == "Configurator.Core.Preparation",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
                ActivityStarted = OnStarted
            };
            ActivitySource.AddActivityListener(_listener);
        }
        public List<string> Events { get; } = [];
        private void OnStarted(Activity activity)
        {
            if (ReferenceEquals(objA: activity.Parent, objB: _activity)) Events.Add(activity.OperationName);
        }
        public void Dispose() => _listener.Dispose();
    }
}
