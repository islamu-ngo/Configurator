# Avalonia Desktop SukiUI Adoption — Provider Responsibility Assessment

Last Updated: 2026-11-29

## Review Metadata

- Mode: planning
- Subject: ISLAMU Configurator Desktop SukiUI adoption and Fluent appearance retirement
- Workstream: `desktop-sukiui-adoption`
- Report kind: planning assessment
- Report status: `current`
- Disposition: `plan-aligned`
- Evidence cutoff: 2026-11-29, after exact archive review and the local-development scope decision; repository source baseline `df695c897479e066867303c962449f9e3a455e04`.
- Reviewed input: `dev/active/desktop-sukiui-adoption/`, revision 2 with the local-development scope amendment:
  - `desktop-sukiui-adoption-plan.md` SHA-256 `dbeff325f0fa6c1054268a087706c43e6bfd238aa40edffea7bdbcbd2f8216eb`
  - `desktop-sukiui-adoption-tasks.md` SHA-256 `5c50e7e71b0996be1015d9fe21153dcfc0abc8144f8679e1bdd5554cdd9675ba`
- Supersedes: this assessment's 2026-11-23 revision only (Git blob `f3ff6fa735b3c974244910e24a0501a6aec6cac5`, SHA-256 `c38cf367d220f6ac59b39ec91b0b01a8cf598cba525710dc3bc5bb3b4cacf81b`); earlier Desktop and cross-client assessments retain their own scope.

## Executive Summary

Proceed with the authorized local-development implementation. The SukiUI package contains an image whose redistribution rights have not been established; no Desktop distribution or release qualification follows from local use. The new interface may render local operations, but may not expose private inputs, authorize writes, or claim a save succeeded before it settled. All five findings remain open.

## Scope

Desktop appearance, shell, secret and output flows; dependency admission and Linux x64 qualification. No new telemetry, persistence, monetization, claim of target authority or changes to other clients.

## Claim Boundary

Design and source traceability only. No package clearance, accessibility certification, runtime, stakeholder, scholarly or release validation.

## Findings

### `IVSD-F001` — Secret custody in generic and isolated UI

**Open · High · Privacy risk.** Operators entrust secrets to local editors, not corner notifications or shared overlays. `SukiDialogHost` may receive typed public Store details or keyboard help, never a workspace or secret viewmodel. `SukiToastHost` receives fixed localized status codes, never arbitrary strings, raw paths, copied values or exceptions. Discovery excludes private answer values and map keys. Secret editors and profile passphrases stay masked; reveal/copy remains explicit, and the owner-bound generator clears its candidate on cancellation without applying it. `IVSD-M001`: Desktop UI/security maintainers validate these boundaries, including off-thread cancellation and late Apply, with synthetic canaries across rendered text, automation and diagnostics. OS clipboard history and screen capture are outside app custody. Evidence: E1–E2.

### `IVSD-F002` — Exact dependency and embedded-asset attribution

**Open · High · Distribution risk.** Redistributors and component authors depend on accurate attribution. The prior rejection of `SukiUI 7.0.1` stands. The exact `.525` and `.533` packages contain identical Icons8 image bytes; the MIT package declaration is not an asset-specific grant. `IVSD-M002`: dependency maintainers reconcile exact hashes, resolved Motion/Simple closure, image/font/glyph provenance and matching notices with actual publish, including exclusion of test-only packages. Local source/test use is authorized; stop distribution and escalate uncertain rights to Steward/legal. Evidence: E1, E3–E4.

### `IVSD-F003` — Honest language and accessibility support

**Open · Medium · Accessibility risk.** Arabic and low-vision operators need truthful choices. `IVSD-M003`: Desktop/docs maintainers retain localization, keyboard access and focus, remove unsupported options and claims, and signpost Browser alternatives without claiming full RTL or WCAG conformance. Evidence: E1–E2.

### `IVSD-F004` — Non-animated defaults on constrained machines

**Open · Medium · Resource risk.** Headless CI and low-resource operators should not depend on continuous shader animation. `IVSD-M004`: Desktop maintainers require flat, non-animated defaults and separate headless and X11 verification. No compositor or efficiency guarantee. Evidence: E1–E3.

### `IVSD-F005` — Physical settlement before close

**Open · High · Integrity risk.** Requesting cancellation does not prove a protected write stopped. At the two-second deadline the close flow reports an unknown outcome and offers `StayOpen` or explicit `ForceClose`; neither outcome authorizes an automatic retry. `IVSD-M005`: Desktop verification owns real close-path tests for a shared close intent, stale completion and buffer clearing after settlement. Linux writes stay create-only (`0600`); a conflicting destination stays unchanged and a partial bundle is reported as such. Unsupported hosts still reject without ordinary-write fallback. Evidence: E1–E2.

## Common Overlooked Failures And Outcomes

One late completion must not both commit output and falsely report a canceled or successful bundle. A passing Headless test does not settle what native window chrome does.

## Recommendations

Stage dependency admission before activation. Reject license-policy bypasses, dual-theme shims, shared secret dialogs and inferred support from test counts.

## Stakeholders

Self-hosting operators, Arabic and low-vision users, maintainers, upstream asset authors and downstream redistributors.

## I-VSD Principles And Domains

Privacy and trustworthy custody (*Amanah*): F001/F005. Truthful support and attribution (*Sidq*, *Wafa bil-'Ahd*): F002/F003. Fair access (*'Adl*): F003. Non-harm and stewardship (*Ihsan*): F001/F004/F005.

## Validation Gaps

Phase 1 exact artifact admission; phases 2–7 behavioral proof; phase 8 independent native and package evidence.

## Escalation Needed

Unclear asset terms → Steward/legal before distribution admission. A local build, a metadata validator pass, or the local-development directive is not clearance. Failed safety or qualification checks block the affected gate. No religious-legal determination is sought.

## Evidence Reviewed

- E1: Exact plan/tasks above, especially plan §§2–9 and the Red/Green gates.
- E2: `MainWindow.axaml.cs`, `DesktopShellViewModel.RequestCloseAsync`, `AvaloniaSecretGeneratorDialogService`, `DesktopCloseLifecycleTests`, and NativeHost `Program.cs`; source only.
- E3: Plan §2.2 source register, dependency-license policy and notice tooling.
- E4: Workstream context archive inventory and the user’s local-development scope decision; the deferred distribution backlog retains the matching embedded-image hashes across all 49 inspected official 7.x archives and the exact font name-table evidence. No redistributed artifact or qualified holdback clearance.

## Missing Evidence

Installed-package behavior, compositor and assistive-technology results, stakeholder feedback and operational outcomes remain unverified.

## Context Inventory

The local-development amendment splits local execution from distribution qualification. It does not change the dependency pin, dual rails, privacy, accessibility or physical-settlement contracts. F001 and F003–F005 keep their original owners and gates; F002 is still open.

## Planning Handoff

- Workstream: `desktop-sukiui-adoption`. Status: `current / plan-aligned` for local development only. Reviewed input: exact amended revision 2 bytes above.
- `IVSD-F001` → `IVSD-M001`: `3.3A/B`, `3.4A`; `TASK-4.1/4.2`, `5.1/5.2`, `6.1/6.2`, `7.1/7.2`, `8.1/8.2`.
- `IVSD-F002` → `IVSD-M002`: `3.7A`; `TASK-1.1/1.2/1.3`, `8.2`.
- `IVSD-F003` → `IVSD-M003`: `3.1A/B`, `3.2A/B`; `TASK-2.1/2.2/2.3`, `3.2`, `4.2`, `8.1/8.3`.
- `IVSD-F004` → `IVSD-M004`: `3.6A`; `TASK-3.1/3.2`, `7.1/7.2`, `8.1/8.2`.
- `IVSD-F005` → `IVSD-M005`: `3.4A`, `3.5A/B`; `TASK-3.1/3.2`, `4.1`, `6.1/6.2`, `8.1/8.2`.
- Before distribution: qualified asset disposition, reviewed notices, exact artifact admission and actual package qualification remain mandatory. The product owner deferred that work to `dev/backlog/desktop-sukiui-distribution-clearance.md`; it is not an active development gate. Refresh on pin/source, custody, accessibility/default, stakeholder or authority, mapping, escalation or evidence-gate changes.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
| --- | --- | --- | --- | --- |
| 2026-11-23 | none | draft | Initial adoption review | Original source/docs and package metadata |
| 2026-11-23 | draft | current | Dual-sidebar and icon decisions | Revision 1; prior blob above |
| 2026-11-28 | current | stale for revision 2 | CTO rewrite changed mitigation and verification gates | Original report retained pending revalidation |
| 2026-11-29 | stale for revision 2 | current / plan-aligned | Reassessed all five findings against the revised gates | Exact revision 2 hashes above |
| 2026-11-29 | current / plan-aligned | stale, then current / plan-aligned for local-only scope | User authorized testing the retained package locally without distribution clearance; reassessed F002 and confirmed unchanged F001 and F003–F005 boundaries | E4; prior plan `2081746b34c6df778104aabb18b6f43fccb5d5b061e8b358b54ee119f932d42b`, prior tasks `2ae75687797cc3d0b93c465c2432e3da6ea9ebd137b28d5c84ae502441f9fdcd`; amended hashes above |
