# ADR: Separate cancellation from observable settlement

> **Status:** Accepted policy; source migration and enforcement tracked separately
> **Decision date:** 2026-12-10
> **Owner:** Core and Presentation
> **Source anchors:** `src/Configurator.Presentation/Workspace/PresentationWorkspace.cs`, `src/Configurator.Artifacts/Publication/ProtectedArtifactPreparation.cs`, `tests/Configurator.Architecture.Tests/Source/AsyncDisciplineTests.cs`, `docs/internal/PRESENTATION_STATE.md`

## Context

Stopping result adoption does not undo a physical operation. An edit or
consent revocation can retire a workspace while a read or a native save is
still settling. Treating cancellation as proof of non-publication is unsafe.

## Decision

- Accept a `CancellationToken` last on asynchronous I/O or long-running
  library operations. Default it only where cancellation is optional; do
  not invent a separate overload for absence. Propagate it to owned calls
  and check it at admission and bounded loop checkpoints.
- `AsyncDisciplineTests.LibraryOperationsKeepCancellationLast` inspects
  compiled task, value-task and async-stream methods in Core, Artifacts
  and Presentation. It checks token position on internal methods too.
  Internal validation and import steps can use the token already bound
  to their work state. The workspace command `ExecuteAsync(Guid)`
  allocates a generation and passes its own token to the operation.
  `RequestCancellationAsync()` dispatches cancellation and
  `WaitForPendingOperationsAsync()` observes physical settlement. Neither
  action may be abandoned by canceling the operation it retires.
  `IAsyncDisposable.DisposeAsync()` also has a fixed, tokenless signature.
- Core, native I/O and CLI operations continue independently of a UI
  synchronization context. Presentation operations that resume into form
  edits or events and client callbacks that update controls explicitly
  preserve their owner's context. Resource-only work can resume independently.
  Do not synchronously wait for unfinished asynchronous work.
- Await asynchronous stream disposal on the same continuation policy as its
  operation. Synchronous handles, in-memory buffers and HTTP clients have
  synchronous release. Finish native callbacks before releasing thread-bound
  state. An operation that owns cleanup must retain it through cancellation.
- Presentation owns operation generations and verifies authority just before
  result adoption. Edit, disposal, replacement, cancellation, and revoked
  custody retire current adoption rights; late results are discarded and
  their owned resources retired. UI event handling may have a `void` return
  only at a real event boundary with explicit top-level containment.
- A protected native publication retains established installation and
  verification facts independently of current workspace adoption. Await
  retirement when the owner needs to observe physical settlement or asynchronous
  cleanup; do not imply that cancellation rolls back the filesystem.

## Consequences

Tests need explicit coordination checkpoints and independent outcome oracles,
not timer-based scheduling assumptions. The
[Presentation state contract](../PRESENTATION_STATE.md) owns precise
lifetime rules. The
[protected artifact contract](../PROTECTED_ARTIFACTS.md) owns effects and
cleanup. Acceptance of this policy is not proof every call site has migrated.
