# Desktop operator workbench — Provider responsibility assessment

Last Updated: 2026-11-29

## Review Metadata

- Mode: planning
- Subject: Desktop operator workbench
- Workstream: `desktop-operator-workbench`
- Report kind: provider-responsibility design assessment
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-11-29
- Reviewed input: desktop worktree evidence `workbench-e2` plus E10, and exact plan/tasks for `workbench-r2.1`. The r1 evidence and receipt remain historical below.
- Supersedes: none; the historical desktop redesign and SukiUI adoption reports retain their own IDs, scopes and approval history.

## Executive Summary

The desktop should make it easy to find the next action without making privileged or irreversible decisions for the operator. Prioritize reachable corrections and legible controls. Keep diagnostics, keys and save receipts accurate but secondary. The provider controls the default information hierarchy, keyboard and localization access, exposure of private data, the meaning of readiness, and the distinction between selecting a recovery method and proving recovery.

The revised plan addresses all six provider-responsibility findings. In particular, filling fields from an import must not make earlier edits appear saved, and a failed replacement must leave the operator's current workspace usable. This is design alignment for exact inputs, not evidence that the safeguards work or authorization to start implementation.

## Scope

Local desktop Open, Configure, Review, Settings and optional diagnostics, plus bounded local recipient-choice metadata. No new distribution authority, telemetry, hosted services or change to target authorization or encryption algorithms.

## Claim Boundary

Repository evidence and planned invariants are not runtime verification, stakeholder validation, accessibility certification, redistribution clearance, legal advice or a religious ruling. The planning invocation is intake agreement only.

## Findings

### IVSD-F001 — Legibility and reachability are product responsibilities

**Open · high · exclusion risk · accessibility and UX · dignity and justice.** Operators using keyboard, assistive technology, scaling, Arabic or dark mode may miss blockers or be unable to reach corrections. The provider chooses controls, foreground/surface pairings, focus order and adaptive presentation. The source confirms narrow column competition and theme-accent sensitivity labels; physical rendering and AT remain unverified. Evidence E1/E5. **IVSD-M001:** use semantic contrast roles, text plus state, single-source correction navigation and real host/AT observations. Owner: Desktop/accessibility qualification.

r2.1 preserves keyboard access to the actual correction even when filters or compact layout hide it; covered background controls are excluded from traversal. Pending and unresolved states must not appear optional. These are specified checks, not findings from an AT run.

### IVSD-F002 — Navigation must not destroy work or advertise false readiness

**Open · high · harm prevention · data stewardship and interaction · amānah.** A picker, profile switch, filter or disclosure can obscure or replace live edits. More convenient navigation must not change answers by implication. Evidence E1/E2. **IVSD-M002:** fenced replacement with explicit discard, current-workspace blocker counts and stable semantic targets; hide, include and clear are distinct operations. Owner: Desktop workspace, with Presentation invariants retained.

E7/E8/E10 exposed two ways to mislead operators: consent could outlive a newer edit, and treating live Fill Fields as fresh adoption could hide unsaved work. r2.1 binds discard to the exact form/revision, keeps the baseline private in Presentation, and tests that undoing a fill leaves earlier edits marked. A full admission history refuses new identities without eviction or forced discard; localized guidance and Continue preserve the live workspace.

### IVSD-F003 — Diagnostics and feedback must stay within custody

**Open · high · confidentiality risk · data handling · amānah and preventing harm.** Operators and people whose deployment data they hold are affected if search, a copy row, a toast or a preview moves private answers into a broader audience. Evidence E2/E3. **IVSD-M003:** metadata allow-list, deliberate existing copy/reveal, redacted diff and retired private drafts/focus after invalidation; prove with synthetic canaries. Owner: Desktop/Presentation privacy review.

The new baseline retains only bounded owner-private state, subject to the same synchronous scrubbing and disposal rules as undo; Desktop receives value-free change facts. Diagnostics keep one draft and recheck ownership after UI dispatch, so resizing or delayed completion cannot restore a retired draft or authorize Apply.

### IVSD-F004 — Preparing files is not deploying them

**Open · high · misleading-authority risk · self-hosting and safety · ṣidq and amānah.** A prominent stepper, green state or permissions badge could imply target acceptance, overwrite permission or successful physical save. Evidence E3. **IVSD-M004:** descriptive steps from real states, correct target/create-only semantics, portable host limitations and separately visible attempt settlement including uncertain outcomes. Owner: Desktop publication adapter; existing Artifacts policy remains authoritative.

A late receipt belongs to the original save attempt, not the newly opened workspace. Unknown settlement calls for checking the destination, not automatic retry, an overwrite, or a deployment-success badge.

### IVSD-F005 — A named recovery choice is not recovery proof

**Open · high · irreversible loss risk · portability and confidentiality · amānah.** Device-only recipients and a replaced or unauthenticated file can mislead an operator into believing they can restore elsewhere. Evidence E4. **IVSD-M005:** bounded unverified choices, exact-file binding, no trial of other credentials, explicit device-only acknowledgement, and precise portable verification against a matching trusted reference. Owner: Desktop and Artifacts peer review.

E9 separates file identity, exact ciphertext and authenticated payload identity. Check the same bytes before credential derivation or key lookup; a roster-derived digest does not supply its own trust. A single chosen portable credential and an independently trusted reference are still required for the recovery claim.

### IVSD-F006 — Qualification and distribution claims must be evidence-bound

**Open · medium · governance risk · maintainers and redistributors · ṣidq and honoring commitments.** Current package closure and visual evidence do not prove all platforms or rights over packaged images. Evidence E5/E6. **IVSD-M006:** no new dependencies or copied assets, use first-party assets or monograms, and separate development evidence from qualified host, stakeholder and redistribution claims. Owner: Desktop maintainers and distribution governance.

Pin-specific native runs and the actual packaged payload are separate from headless and prior-adoption results. Missing host, AT, representative operator or redistribution evidence still limits the corresponding claim; it is not supplied by planning alignment.

## Recommendations

Accept all six mitigations for planning, not as completed controls. Reject another theme/framework migration, automatic credential trials, permanent exposure of diagnostics, and all-clear badges that imply deployment. Preserve documented protocols behind operator-friendly views rather than erasing audit context.

## Stakeholders

First-time operators, daily operators, keyboard and assistive-technology users, Arabic/RTL and scaled-display users, maintainers authoring definitions, security reviewers, owners of private configuration data and those recovering copies on another machine, support staff, and redistributors. The provider can change defaults and wording; it cannot guarantee another party’s key availability or target policy.

## I-VSD Principles And Domains

Amānah (entrusted data and truthful recovery), ṣidq (accurate readiness and qualification), justice and dignity (accessible participation), and prevention of avoidable harm inform the design. Portability, support, privacy and operations apply. Monetization, payments, content moderation, AI ranking, federation and tenancy are not introduced.

## Validation Gaps

Design/source evidence only. Require negative tests, live rendered checks, assistive-technology tasks, and operator task observations before scope-specific claims. Keep screenshots synthetic and distinguish the screenshots described by the requester from independently captured evidence.

## Escalation Needed

- Before merging recovery changes: Artifacts/security owner peer review of descriptor binding, clear boundaries, and confirmation semantics.
- Before external accessibility/platform or ease-of-use claims: named hosts and AT plus representative operator evidence, reviewed by Desktop/accessibility owners.
- Before redistribution: exact package/assets clearance through the existing Desktop SukiUI distribution backlog. No implementation-time license conclusion drawn.
- No scholarly ruling requested or required for these UI recommendations. Refer any new religious-legal conclusion to qualified Sunni authority, and legal rights determinations to qualified legal/distribution authority.

## Evidence Reviewed

- E1 `MainWindow.axaml`, `DesktopNavigationViewModel`, `WorkspaceActionBar.axaml`, `FieldTemplates.axaml`, and source-level visibility/width rules.
- E2 `DefinitionLoaderViewModel.SelectDefinitionAsync` / `LoadDefinitionAsync` and `PRESENTATION_STATE.md` workspace projections/undo.
- E3 `DocumentEditorViewModel`, `DesktopInspectorView.axaml`, `ArtifactPublisherViewModel`, `DesktopPublicationOperation` and current value-free toast adapter.
- E4 `ProfileManagerViewModel`, `NativeProfileContainerCodec`, `ProfileRecoveryVerifier` and separate vault read/policy boundaries.
- E5 `PROJECTS.md` native evidence boundaries, SukiUI adoption context and W3C WCAG2ICT.
- E6 Pinned dependency manifest, existing SukiUI distribution backlog, and repository clean-room/IP governance.
- E7–E9: [r2 plan evidence](../../dev/active/desktop-operator-workbench/desktop-operator-workbench-plan.md#2-source-grounded-current-state) on status/change facts, clear-before-admission and recovery identity distinctions. These are carried source observations, not fresh runtime evidence.
- E10: `DesktopImportReviewViewModel.cs:199–215,283–292`, `DefinitionImportState.cs:159–203`, and `DefinitionFormModel.cs:1511–1546` establish that Fill Fields adopts an import into the current form as an undoable mutation. The corrected baseline policy and tests are planned, not implemented.

## Missing Evidence

Exact reported capture environment and assets, release-target platform/AT observations, representative stakeholder research, and image redistribution evidence. None is replaced by judgement or package build success.

## Context Inventory

Integrated planning intake; pre-release compatibility policy; current dirty adoption baseline; shared Presentation state; independent native publication and local profile authority. Material choices resolved from user mandate and repository boundaries; no additional scope decision outstanding.

## Common Overlooked Failures And Outcomes

Stale correction focuses the wrong field; narrow disclosure traps Tab; safe feedback repeats a protected value; canceled save writes anyway and is misreported as no file; recipient roster changes under a selected row; an OS-bound key is mistaken for verified portability.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence |
|---|---|---|---|---|
| 2026-11-29 | — | draft | Shared evidence and provider intake | `workbench-e1`, E1–E6 |
| 2026-11-29 | draft | current / plan-aligned | Revalidated all six pairs against the completed scenario and task contract; no planning-stage escalation outstanding | `workbench-r1`, exact plan/tasks below |
| 2026-11-29 | current / plan-aligned | stale for r2 | CTO material rewrite changed admission/change-tracking responsibilities and F002/M002 mapping | `workbench-r2`; original report SHA-256 `067f6b3a2251f1627858f635e582de48074c7b880bea47d16ca91337c1168c91` |
| 2026-11-29 | stale for r2 | current / plan-aligned for r2.1 | Rechecked all six pairs; distinguished live import from fresh adoption and specified actionable, non-destructive capacity refusal | `workbench-r2.1`, E7–E10 and exact hashes below |

### Historical exact-input receipt — workbench-r1

- Plan SHA-256: `97abdfdca5730803c00181511ef24a0dd733431733853d93bf702f8bdac96545`.
- Tasks SHA-256: `b0977634caffd30e6a1d6800b9f1a475c7243dbef63aaefe1a2022e1a31a27ec`.
- Artifact paths: `dev/active/desktop-operator-workbench/desktop-operator-workbench-{plan,tasks,context}.md`. Context supplies working-tree and approval boundaries, not acceptance evidence.
- Revalidation confirmed: F001 has concrete visual and correction/access tests; F002 guards dirty-workspace replacement and intentional unset; F003 constrains search, previews and feedback; F004 distinguishes readiness, receipt and target authority; F005 requires bound selection and separate portable proof; F006 assigns native, stakeholder and distribution claims to appropriate gates. Open findings and accepted design mitigations are not resolved controls.

### Current exact-input receipt — workbench-r2.1

- Plan SHA-256: `ce941333352a54adb83f5c0e0fa478e069bcef8e7aad17c3cb163167fbb1a23d`.
- Tasks SHA-256: `43c1537ad50f22bf2a3dacb54b6c06ca1c4aad3789aca88421aad32f43da38cb`.
- Native `sha256sum` on the same plan/tasks paths above, after updating the mitigation and readiness metadata. Context is not part of the exact-input binding. All six findings remain open pending implementation evidence; no planning-stage escalation remains.

## Planning Handoff

- Workstream: `desktop-operator-workbench`
- Status: current / plan-aligned for r2.1. The CTO architectural review pertains to r2; this receipt is not fresh CTO approval or user implementation authorization.
- Reviewed input: `workbench-r2.1` (bound above), evidence `workbench-e2` plus E10.
- Findings and mitigations: `IVSD-F001`–`IVSD-F006` pair with `IVSD-M001`–`IVSD-M006` respectively.
- Required plan mappings (see plan §9): F001/M001 → S1/S3/S9 and TASK-1.1/1.2/2.3/4.5; F002/M002 → S3/S5/S6 and TASK-2.0a–c/2.1/2.3/2.4/3.2; F003/M003 → S4/S5/S9 and TASK-3.1–3.3/4.2; F004/M004 → S7 and TASK-4.1/4.2; F005/M005 → S8 and TASK-4.1/4.3/4.4; F006/M006 → S1/S9 and TASK-1.3/4.5/EXIT.
- Escalations required before: recovery merge, scoped external claims, or redistribution as applicable above.
- Refresh on material changes to scope, default visibility or accessibility, search/copy/toast data, edit/discard behavior, admission, output trust/settlement, profile recipient/recovery behavior, package/assets or mapped tasks. Re-enter planning mode and rebind before claiming alignment.
