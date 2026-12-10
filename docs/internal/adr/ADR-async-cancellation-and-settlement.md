# ADR: Separate cancellation from observable settlement

> **Status:** Accepted policy; source migration and enforcement tracked separately
> **Decision date:** 2026-12-10
> **Owner:** Core and Presentation
> **Source anchors:** `src/Configurator.Presentation/Workspace/PresentationWorkspace.cs`, `src/Configurator.Artifacts/ProtectedArtifactPreparation.cs`, `docs/internal/PRESENTATION_STATE.md`

## Context

Stopping result adoption does not undo a physical operation. An edit or
consent revocation can retire a workspace while a read or a native save is
still settling. Treating cancellation as proof of non-publication is unsafe.

## Decision

- Accept a `CancellationToken` last on asynchronous I/O or long-running
  library operations. Default it only where cancellation is optional; do
  not invent a separate overload for absence. Propagate it to owned calls
  and check it at admission and bounded loop checkpoints.
- Library awaits must not depend on capturing a UI context. Adapters dispatch
  adoption explicitly to the owning UI context. Do not synchronously wait
  for unfinished asynchronous work.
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
