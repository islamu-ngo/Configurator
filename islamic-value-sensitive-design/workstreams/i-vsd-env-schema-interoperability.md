# Opening an environment schema without inheriting runtime authority

Last Updated: 2026-12-03 Europe/Brussels

## Review Metadata
- Mode: planning
- Subject / workstream: env-schema-interoperability
- Report kind: feature planning handoff
- Report status: current (r3, exact technical inputs below)
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-03
- Reviewed input: exact r3 technical plan/tasks, with prior r1/r2 inputs retained below as history
- Supersedes: none
- CTO: r2 alignment reconfirmed after planning revalidation (2026-12-03) for r2 only. The r2 approval note described the review and offline documentation scope at that time; this r3 I-VSD review confers no execution authority or CTO disposition.

## Executive Summary

A maintainer should be able to describe an environment variable once. An operator should be able to open that description without installing a runtime, contacting the author's secret manager, or mistaking incomplete preparation for successful deployment. The provider controls which syntax receives authority, what leaves local memory, what the UI calls ready and what is advertised to agents. Bound those decisions, not just the parser.

The plan assigns each mitigation to a testable outcome and an owner. The r2 design replaced fabricated standalone identity with a preparation-only model, required a positive control for same-content reopen, and described native rechecks as mutation detection, not an atomic snapshot. The r3 amendment keeps those boundaries and lets operators distinguish the latest available development schema from a real release. A released digest remains immutable; a reviewed alias reuses a schema, not a compatibility certificate. Plan alignment assesses those commitments, not whether the software has passed them or anyone has authorized publication.

## Scope

Standalone scaffolding, ephemeral opening, reusable fragments, validation, derivation, operator comprehension, packaging, discovery and collaboration. Includes indirect stakeholders whose service credentials an operator holds. Excludes remote execution and deployment, not their consequences if accidentally introduced.

## Claim Boundary

This is design reasoning, not a religious ruling, legal opinion, security audit, usability result, partner endorsement or implementation approval. Evidence is documentary and structural, not observed operation of the proposed system.

## Findings

**IVSD-F001 — A source file may contain private data even when called a schema.** High, accepted design risk (Amanah; data custody). A literal, free-text comment, vault locator or its reflection in an error can reach a public cache or release. A later `@public` or enrichment must not undo a protected dependency. **IVSD-M001:** Core must classify before mapping, drop private metadata, keep diagnostics value-free and propagate the highest sensitivity transitively. Browser must fence stale results on consent withdrawal. Evidence E2/E4; Core and Presentation owners validate with synthetic canaries, including failure paths.

**IVSD-F002 — Opening a file is not delegating execution.** High, accepted threat (La Darar; infrastructure). Maintainers and local operators cannot reasonably audit arbitrary graphs or third-party code at admission. A safe first read does not prove a later read is the same file. **IVSD-M002:** no execution/network; bound the complete graph, reject ambiguous precedence, recheck native identities before returning a candidate, fail unsupported hosts closed. Evidence E2/E3; Artifacts owner qualifies actual host before support claims.

**IVSD-F003 — A successful translation can tell a false story.** High, accepted comprehension risk (Sidq, Bayan; UX/support). A repository may expect a missing runtime resolver, may distinguish empty from absent, or may depend on a control which must never be emitted. **IVSD-M003:** make losses inspectable, block unresolved required outputs, distinguish draft/prepared/target-verified, present non-emitted controls and an accessible standalone-mode disclosure. Evidence E1/E2/E4; CLI and surface owners validate in both languages; failures must offer a safe correction.

**IVSD-F004 — Portability must include people, not only file bytes.** Moderate, accepted exclusion risk (Adl, Itqan; accessibility and portability). Arabic readers, keyboard-only users and disconnected operators should not need a developer's locale, OS time zone registry, mouse, server or vault account. **IVSD-M004:** pinned offline lexical rules, consistent four-surface behavior, localized accessible guidance, source-owned translations; keep manual AT, editorial and independent operator confirmation distinct from tests. Evidence E2/E4; interface and packaging owners qualify what they ship.

**IVSD-F005 — Discovery can amplify an unwarranted trust claim.** Moderate, accepted governance risk (Sidq, Amanah; strategy, AI and governance). An agent reading a skill or an ecosystem maintainer receiving an email could mistake a static subset for full compatibility, formal sponsorship, or production readiness. An unreviewed dataset or externally copied fixture could also compromise distribution. **IVSD-M005:** first-party conformance evidence, source-free handoff, notices and independent design review; publish only curated static discovery and make the Steward responsible for all external communications. Evidence E1/E5; legal/distribution reviewer for uncertain rights.

## Recommendations

Prefer a subset that refuses unrepresentable behavior over a permissive importer that quietly weakens it. Reject last-writer-wins merging and public Browser vault authentication even if technically possible. Reject scraping upstream tests as a shortcut to conformance. Offer a manual *application value* path, not a prompt for control-plane credentials. Make a missing approval block the specific send, redistribution or claim, not unrelated engineering.

## Stakeholders

Direct: application maintainers, translators, operators, accessibility users, agent-skill consumers, reviewers and Store curators. Indirect: service users whose data an exposed credential can unlock; upstream specification contributors and rights holders. Stakeholders did not participate in this assessment.

## I-VSD Principles And Domains

Amanah: custody through all transformations. La Darar: bounded resource use and no borrowed authority. Sidq/Bayan: visible losses and honest evidence. Adl/Itqan: equivalent access and reproducible contracts. Strategy, UX, code, data, release, support and evaluation apply; no payments, ranking, moderation or religious content decision.

## Validation Gaps

No measured parser cost or package delta, cross-host qualification, real RTL/AT observation, upstream agreement or rights approval for a particular data bundle yet. Track as separate evidence, not assumed outcomes.

## Escalation Needed

No pre-planning religious determination. Steward before contact, speaking for the organization, public launch or claiming conformance; qualified legal/distribution reviewer before importing disputed materials or making governance commitments. A religious-legal or certification claim would require qualified Sunni scholarly review; do not make one. Security owner before any change to custody or privilege.

## Evidence Reviewed

- E1: [strategy report](../../dev/report/varlock-env-schema-analysis.md), §§1–7; public-interface evidence, not market validation.
- E2: [repository authority](../../AGENTS.md), [authoring compiler](../../src/Configurator.Core/Definitions/Authoring/DefinitionAuthoringCompiler.cs), [runtime admission](../../src/Configurator.Core/Definitions/DefinitionAdmission.cs).
- E3: [native directory ADR](../../docs/internal/adr/ADR-native-directory-acquisition.md), [Store contract](../../docs/internal/DEFINITION_STORE.md).
- E4: [launch contract](../../docs/internal/LAUNCH_CONTRACT.md), [anti-conditioning rationale](../../docs/internal/TRUST_BOUNDARY_AND_ANTI_CONDITIONING.md).
- E5: [IP governance](../../docs/internal/legal/IP_GOVERNANCE.md); research register and qualification boundaries in the task context.
- r3 documentary evidence: plan “Store amendment r3” and §3 S08/S10, §6 Phase 7 and §9; tasks Phase 7 and its exit; [public Store contributor contract](../../store/README.md) and [public operator guide](../../docs/public/definition-store.md). Context supplies the migration baseline locator, not a substitute for the bound plan/tasks or proof of acceptance.

## Missing Evidence

No interviews, independent implementation, operational telemetry (not requested or permitted), legal clearance for a specific collaboration, partner acceptance or published product receipts.

## Context Inventory

One shared technical intake; public facts separated from provider decisions. No need for a second product or data inventory. Local implementation, remote hosting, standardization and legal stewardship are distinct authorities.

## Common Overlooked Failures And Outcomes

A dropped private default may survive in a log; a public alias may reconstruct a protected value; a diamond include may repeat work; a replaced source can race publication; an ephemeral identity may poison revision history; an inaccessible banner can technically exist but never reach a reader. Verify absence of these outcomes, not simply presence of validation code.

## Review Lifecycle

| Date | Previous | New | Reason |
|---|---|---|---|
| 2026-12-03 | — | draft | Evidence and decisions inventoried before designing phases. |
| 2026-12-03 | draft | current | Revalidated the completed r1 triad against E1–E5: floor/retirement, capture, loss, equivalent access and release-claim controls all have scenarios, work and escalation gates. |
| 2026-12-03 | current | stale | The r2 CTO rewrite changed the standalone identity model and the custody and negative-test obligations behind M001–M003 (plan §9, §13 Blocker). |
| 2026-12-03 | stale | current | Independently revalidated all five pairs against the exact r2 plan/tasks bytes. Each mitigation is equal or stronger; no finding, stakeholder, default or escalation gate weakened. See r2 revalidation below. |
| 2026-12-03 | current | stale | The r3 software-version amendment replaced the r2 Event snapshot proposal and changed the Store release and delivery obligations in S10 / Phase 7. |
| 2026-12-03 | stale | current | Revalidated the exact r3 technical inputs below; all five pairings and existing gates remain binding. |

## Planning Handoff

- Workstream: env-schema-interoperability. Status: current / plan-aligned for the exact r3 technical inputs below. r1/r2 bindings and dispositions are historical.
- r1 reviewed [plan](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-plan.md) SHA-256 `f533da72a82a5c36f3589200cad9cd758380e273df05294d7e8b4bcbedf5b055`; [tasks](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-tasks.md) `8b6950db30db7a672044d932f45d89b627d4a384a73d12708d50011f29ebc492`; [context](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-context.md) `f256d4ee710320757ba8d34676d7c9e950543636dc4d1370e4f37b7573f9dc8a`.
- IVSD-F001 → IVSD-M001: S04/S06/S12; TASK-4.1, TASK-5.1, TASK-8.1. IVSD-F002 → IVSD-M002: S06/S08/S09; TASK-5.2, TASK-6.1, TASK-6.2.
- IVSD-F003 → IVSD-M003: S03/S05/S07/S11; TASK-3.2, TASK-4.3, TASK-5.3, TASK-8.2. IVSD-F004 → IVSD-M004: S02/S10/S11/S12; TASK-2.2, TASK-7.3, TASK-8.3.
- IVSD-F005 → IVSD-M005: S01/S13; TASK-1.1, TASK-1.2, TASK-9.2. Steward/legal gates apply before outward claims, uncertain redistribution or commitments, not before drafting.
- r2 reviewed technical inputs: [plan](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-plan.md) SHA-256 `faeb927c60a0c7aa2c59a76db16e511e23184060775f977de6ee1637d997014f`; [tasks](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-tasks.md) `f5bde903107b7220dcc3928b833340d5ae64a6b55251e4a1a3da7ab92077c0c7`. Context isn't hash-bound: it records this binding and would be circular. A later metadata-only sync of plan/tasks (revision label, I-VSD status, approval line) doesn't reopen this review; the parent binds those final hashes here.
- Final r2 files after review-status synchronization: plan SHA-256 `0d198c262aea41b9a1f6317af9a353ae5b6d60ff4f1c91c3a31e0ac00faa620e`; tasks SHA-256 `57e645a4b005302de33aacdccda2ef9f6ab38a7cf405ec220aae4e1b80e8cdf4`. No scenario, task, commit packet or mitigation changed in that synchronization.
- Historical r2 assessment: plan §9 kept the r1 mapping table unchanged. The five assessments and remaining-evidence notes that follow describe r2 only, including its Store packet numbering, flagship freeze and ratchet status.
- **M001 (custody):** S04/S12 boundary question covers identical bytes in A and B. TASK-4.1 `DerivedValueWorstBreakTests` and TASK-8.1 `EnvSchemaWorstBreakTests` (Presentation and Browser) hold A at a barrier, revoke or reopen as unconsented B, release late, and assert no canary in any public sink. Both require the positive control, so "refuse everything" can't pass. Plan §5E.3: a fresh workspace per open; the content digest never grants permission or continuity. TASK-4.2 applies the static floor of every dependency, guards included. Aligned.
- **M002 (file authority):** TASK-5.2 runs a three-tier whole-file scan before pick/omit, so selection can't hide a forbidden directive (S05/S06 boundary question). TASK-6.2 states that device/inode/size/time/digest rechecks detect mutation and are not an atomic snapshot, and that Core gets no paths or resolver callbacks. TASK-6.1 Red uses real descriptor/barrier fixtures. TASK-7.1 builds Store output in disposable, unserved staging and proves invalid input leaves the previous index and bytes unchanged. Aligned.
- **M003 (honest readiness):** TASK-8.2 C8.0 introduces `PreparationDefinition` with no family, revision or publisher, and an Architecture metadata test proves registry, history, profile, Store and signature APIs reject it. That removes the false-identity path r1 left open. TASK-4.3 checks independently written destination bytes apart from the codec round-trip, with no bare inherited `KEY` and no Compose `$` interpolation. TASK-5.1/5.3 keep the loss ledger, fail-closed limits and an explicit `--on-unsupported`. Aligned.
- **M004 (access and portability):** TASK-2.2 validates under en/ar with a pinned, hashed IANA data-only snapshot and no host timezone database or network. TASK-8.3 requires disclosure at open, review and export, plus bidi, keyboard focus and screen-reader status. TASK-8.4 gives headless checks and assistive-technology/editorial review separate dispositions and says an unavailable host or AT isn't a pass. Aligned.
- **M005 (claims and discovery):** TASK-1.1 sets the source-free handoff and independent review before merge. TASK-1.2 drafts outreach only; nothing is sent, posted or committed. TASK-9.1/9.2 restrict discovery to public, version-matched first-party content with a real 404 and no deployment. The settled-input release checks run schema, ratchet, Store parity, license policy, locked restore and fresh package inputs once, and record named open gates rather than claiming a pass. Aligned.
- Remaining evidence, not changes-required: no implementation, measured WASM/package delta, cross-host race, real AT/RTL or operator observation exists yet. The IANA dataset release and its rights need approval before C2.2 ships. The Terminal PTY qualification owner in C8.5 is still unnamed and must be named from `PROJECTS.md` before that edit. The Event-owned flagship freeze (TASK-7.1) and the dirty `frozen-contract-baseline.json` are technical gates that can block packets; they don't change provider responsibility.
- This is an assessment. It isn't CTO alignment, user execution approval, partner approval or permission to send anything.
- Keep all five finding/mitigation pairs stable. Reopen on changes to sources, limits, data exposure, release authority, stakeholders, defaults, accessibility, included features or mapped tasks. Formatting and checked boxes alone do not change provider responsibility.

### r3 exact-input revalidation

- **Technical SHA-256:** plan `7124bc6a311afd9d4c2fb20e4c9fecc8db38f48751ac97142cca7cc7f2a11340`; tasks `bdda8de9b195b87d5e65fb4800d498858e040788c0df321295679a03a17b69d2`. A later checkbox-only update does not change the design; record its final hashes only after they are supplied and the status-only delta is confirmed.
- **Truthful availability (M003/M004/M005; S10 / TASK-7.2–7.3 and phase exit):** Event has one editable, explicitly unreleased `v0.1`. “Latest” means available in that catalog, not latest released or target-ready; ambiguity requires a choice. The nine editing checkpoints are not same-version release history. Fresh admission may see newer development bytes; a pinned workspace keeps its admitted digest.
- **Immutable releases and deliberate reuse (M004/M005; S10 / TASK-7.1–7.3 and phase exit):** Freeze on actual release, never reclassify a release as development. A reviewed exact later-release alias selects an existing immutable digest for unchanged schema semantics; it neither creates a snapshot nor certifies target compatibility. A changed schema gets a new software-tag file. CI baseline conversion accepts only the exact old inventory SHA-256 `65fa523a94197517935f80bdb4ebcdf663013dab14de95b8c05ea38687248400`, retaining genuine Grafana and minimal-example released digests. This is a one-time migration check, not a legacy reader or a historical grant of publisher trust, signing, publication or apply authority.
- **Current source proof (M001/M002/M005; S08/S10 / TASK-7.2):** Bind delivery to the exact current declared source closure independently of canonical release identity. A changed closure, even with identical canonical output, needs new proof; stale receipts confer no authority. The final recheck detects observed mutation, not future changes. Keep validation in unserved staging; refusal leaves prior served bytes alone. Existing custody, offline/accessibility, discovery and Steward/legal gates remain in force.
- This is design evidence only. The amended Phase 7 exit still owns the producer/consumer, delivery and migration verification; this review does not accept a package, release, target startup or deployment, or grant new authority.
