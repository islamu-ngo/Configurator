# Configurator Architecture And Code Quality Remediation — I-VSD Planning Assessment

Last Updated: 2026-12-08 Europe/Brussels

## Review Metadata

- **Mode:** planning.
- **Subject / workstream:** `configurator-architecture-quality-remediation`.
- **Report kind:** Provider-responsibility planning assessment.
- **Report revision:** `caqr-ivsd-r1`.
- **Report status:** `current`.
- **Disposition:** `plan-aligned`.
- **Evidence cutoff:** 2026-12-08.
- **Reviewed input:** `dev/report/configurator-architecture-code-quality-review-2026-12-08.md` and the triad under `dev/active/configurator-architecture-quality-remediation/` (`plan.md`, `tasks.md`, `context.md`).
- **Supersedes:** none (new workstream).
- **User direction:** Full implementation is authorized in principle for this greenfield pre-release utility; no commit, remote release or trust activation authority follows from this report.

## Executive Summary

The remediation plan preserves the provider's responsibilities: local custody of answers and secrets, truthful capability/support claims, accessible and responsive clients, protected native output, and honest evidence. The plan's eight findings map to mitigations that constrain provider-controlled decisions (admission, consent, generation fencing, native authority, qualification wording, release authority, shared semantics, maintainability). No finding is dropped into a backlog; each mitigation is assigned to concrete phases/tasks. `plan-aligned` means the mitigations address the identified provider-controlled risks; operational qualification remains open and is not implied by plan approval.

## Scope

Covered: dependency direction, clean-code size/complexity, strong typing, named-argument readability, security analyzer baseline, library conventions, async discipline, exception handling, testing, documentation parity, platform decomposition, browser custody, protected output, presentation state ownership. Excluded: new backend, telemetry, answer-bearing network requests, answer storage, target administration, signing activation, Event/SecretKit code porting.

## Claim Boundary

This is provider-responsibility design reasoning for an offline configuration utility. It is not a fatwa, Sharia certification, legal opinion, penetration test, or evidence of ethical outcomes. No religious-legal conclusion is made; a contested religious-legal claim requires qualified scholarly authority.

## Findings

### IVSD-F001 — Admission and editing completeness must remain truthful

A definition admitted by Core must have a truthful interactive capability path across all four clients. Incomplete renderer support must remain explicit before any capability claim or release.

- **Lifecycle / severity / claim:** open / high / packet-supported capability gap.
- **Principles / domains:** Sidq, Promise-Keeping, Ihsan; Strategic, Design, Technical, Evaluation.
- **Stakeholders:** integrators, definition authors, users moving between clients.
- **Provider decision:** root-shape capability admission and shared editing semantics.
- **Mitigation:** IVSD-M001 — complete root-shape editing and cross-client conformance; preserve explicit absence and unowned-entry safety.
- **Owner / next validation:** Core and Presentation maintainers with all client owners; independent root-map/root-variant vectors.
- **Escalation:** incomplete renderer support must remain explicit before capability claim or release.
- **Maps to:** REQ-ARCH-1, Phase 2/3 tasks, TASK-2.3, TASK-2.4.

### IVSD-F002 — Custody must follow explicit permission and lifetime owners

Revoking secret-entry permission must retire associated editor buffers and prepared output through an explicit binding to workspace/generation, not DOM discovery. Shared sensitivity facts must prevent client drift.

- **Lifecycle / severity / claim:** open / high / custody and exposure concern.
- **Principles / domains:** Amanah, Rights of People, La Darar, Haya, avoiding Tajassus; Design, Technical, Operational, Governance.
- **Stakeholders:** secret-entry users, shared-device users, maintainers.
- **Provider decision:** consent binding, sensitivity projection, buffer retirement, static serving policy.
- **Mitigation:** IVSD-M002 — explicit consent and generation binding with bounded static asset policy; share sensitivity facts.
- **Owner / next validation:** Browser, Presentation and Host maintainers; synthetic revocation/replacement/disposal races.
- **Escalation:** Browser custody and Host security review before release qualification.
- **Maps to:** REQ-SEC-3, REQ-SEC-2, Phase 1 TASK-1.1, TASK-1.2, TASK-1.7.

### IVSD-F003 — Responsiveness is part of usable and equitable control

CPU work on the UI thread must not make cancellation/correction inaccessible. Native save recomposition and whole-root refresh must be bounded; Browser nested subtree work must be bounded with generation checks. No answers to workers or network.

- **Lifecycle / severity / claim:** open / high / execution-boundary concern (empirical severity unmeasured).
- **Principles / domains:** Adl, Ihsan, La Darar, Rights of People; Design, Technical, Operational, Evaluation.
- **Stakeholders:** keyboard, Arabic/RTL, assistive-technology and slower-device users; native operators.
- **Provider decision:** work partitioning, UI-thread adoption, focus and cancellation behavior.
- **Mitigation:** IVSD-M003 — bounded owner-specific work and inclusive real-surface measurement; preserve feedback budgets (50 ms at 1x, 200 ms at 4x).
- **Owner / next validation:** Presentation and native/Browser client owners with accessibility reviewers.
- **Escalation:** no responsive/accessible qualification until host/device/AT evidence supplied.
- **Maps to:** REQ-ASYNC-1, REQ-PLAT-1, Phase 2 TASK-2.6, Phase 5.

### IVSD-F004 — Failure messages must preserve truth and privacy

Typed failures and shared value-safe correction facts must explain what the user can do without echoing answers, restricted content or private paths. Preparation does not confer target acceptance/apply authority.

- **Lifecycle / severity / claim:** open / high / failure classification gap.
- **Principles / domains:** Sidq, La Darar, Amanah, Ihsan; Design, Technical, Operational, Evaluation.
- **Stakeholders:** CLI automation consumers, Terminal users, support maintainers, people whose secrets are entered.
- **Provider decision:** typed result semantics, route coverage, correction projection.
- **Mitigation:** IVSD-M004 — typed failures, shared correction semantics, end-to-end CLI route assurance.
- **Owner / next validation:** Terminal, CLI and Presentation maintainers.
- **Escalation:** diagnostic privacy review before release.
- **Maps to:** REQ-EXC-1, REQ-SEC-3, Phase 1 TASK-1.5, TASK-1.7.

### IVSD-F005 — Native authority must stay explicit when acquisition moves

Moving filesystem acquisition outside Core improves inspectability only if the safety contract travels with it (descriptor/snapshot/recheck). Generic save must not imply protected writes on unsupported hosts. Create-only, conflict refusal, per-file outcomes preserved.

- **Lifecycle / severity / claim:** open / high / proposed native authority migration.
- **Principles / domains:** Amanah, La Darar, Sidq, Promise-Keeping; Technical, Operational, Governance, Evaluation.
- **Stakeholders:** native operators, file owners, downstream recipients, cross-platform users.
- **Provider decision:** acquisition ownership, protected-save capabilities, receipt semantics.
- **Mitigation:** IVSD-M005 — relocate acquisition with invariant-preserving contracts and explicit host capability refusal.
- **Owner / next validation:** Core and Artifacts maintainers with native client owners.
- **Escalation:** actual-host protected-output qualification before support claims.
- **Maps to:** REQ-BUILD-1, Phase 2 TASK-2.5, Phase 1 TASK-1.3.

### IVSD-F006 — Qualification claims must remain narrower than evidence

Support claims must be scoped to client, payload, package, host, locale and measurement conditions. Existing Browser/deployment, device, AT and participant obligations carried into later phases. No overstatement from unit tests or historical X11 checks.

- **Lifecycle / severity / claim:** open / high / qualification constraint.
- **Principles / domains:** Sidq, Adl, avoiding Gharar, Promise-Keeping, Ihsan; Strategic, Design, Operational, Governance, Evaluation.
- **Stakeholders:** users selecting supported hosts, accessibility-dependent users, operators, release/support teams.
- **Provider decision:** support wording, measured cohorts, qualification gates.
- **Mitigation:** IVSD-M006 — retain scoped qualification obligations and publish only evidence-backed support claims.
- **Owner / next validation:** release/support owner, client owners, accessibility/participant coordinators.
- **Escalation:** actual-host, AT and stakeholder gates before broad support/usability claims.
- **Maps to:** REQ-DOC-1, Phase 6 TASK-6.1, TASK-6.2.

### IVSD-F007 — Release evidence and signing require independent authority

Durable, value-safe evidence binding reviewed source, generated outputs, dependency provenance, checks and exact distributed artifacts. Generic validation separated from signing activation. Configurator must establish its own custody/promotion/revocation/distribution approval independently; no Event trust transfer.

- **Lifecycle / severity / claim:** open / high / release-governance requirement.
- **Principles / domains:** Amanah, Sidq, Promise-Keeping, Rights of People; Strategic, Technical, Operational, Governance, Evaluation.
- **Stakeholders:** release stewards, recipients, downstream MIT redistributors, contributors.
- **Provider decision:** evidence retention, artifact binding, signer promotion, publication gates.
- **Mitigation:** IVSD-M007 — durable safe provenance and independently authorized signing activation.
- **Owner / next validation:** release engineering and authorized release steward.
- **Escalation:** signed publication fails closed until independently authorized custody/promotion exists.
- **Maps to:** REQ-BUILD-1, Phase 6 TASK-6.4, TASK-6.5, TASK-0.8.

### IVSD-F008 — Shared semantics and cohesive owners reduce recurring governance failures

Cohesive orchestration with clear lifetime owners for consent, preparation, import and publication, keeping one accepted state and generation fences. Shared semantic facts prevent policy drift. Semantic intent validation and independently specified recursive conformance make contributor obligations executable.

- **Lifecycle / severity / claim:** open / medium / maintainability/governance concern.
- **Principles / domains:** Ihsan, Amanah, Promise-Keeping, Sidq; Strategic, Technical, Governance, Evaluation.
- **Stakeholders:** maintainers, contributors, definition authors, all client users.
- **Provider decision:** orchestration cohesion, semantic ownership, intent rules, conformance strategy.
- **Mitigation:** IVSD-M008 — cohesive lifetimes, semantic tooling, cross-client maintenance exercises.
- **Owner / next validation:** Presentation/client owners and AgentWorkflow maintainers.
- **Escalation:** material shared-state or authority changes require renewed invariant review.
- **Maps to:** REQ-CLEAN-1, REQ-TYP-1, REQ-READ-1, Phase 2/4/5 tasks.

## Recommendations (mitigation → acceptance evidence)

| Mitigation | Concrete planning obligation | Maps to |
|---|---|---|
| IVSD-M001 | Complete root maps/variants in shared state; cross-client conformance; preserve explicit absence and unowned-entry safety. | REQ-ARCH-1, Phase 2-3 |
| IVSD-M002 | Explicit consent/generation binding; zeroization; redaction tests; revoke clears secret leaves + prepared output. | REQ-SEC-2, REQ-SEC-3, Phase 1 |
| IVSD-M003 | Bounded native work; owner-thread adoption; Browser descendant bounds + generation checks; responsiveness budgets. | REQ-ASYNC-1, REQ-PLAT-1, Phase 2/5 |
| IVSD-M004 | Typed operational/cancellation/validation outcomes; shared value-safe correction facts; CLI route assurance. | REQ-EXC-1, REQ-SEC-3, Phase 1 |
| IVSD-M005 | Preserve descriptor/snapshot/recheck; create-only publication; unsupported-host rejection; no ordinary-file fallback. | REQ-BUILD-1, Phase 1-2 |
| IVSD-M006 | Client/host/package/payload evidence matrix; scoped support wording; dual-doc parity. | REQ-DOC-1, Phase 6 |
| IVSD-M007 | Durable safe release evidence; retention/retrieval ownership; artifact binding; independent signing activation. | REQ-BUILD-1, Phase 0/6 |
| IVSD-M008 | Cohesive lifetime owners; shared semantic facts; semantic intent validation; independent recursive conformance. | REQ-CLEAN-1, REQ-TYP-1, REQ-READ-1, Phase 2/4/5 |

## Stakeholders

Operators/integrators (correct output, recoverable partial publication, clear unsupported-host behavior); novice/technical users (actionable correction without exposing values); Arabic/RTL, keyboard and assistive-technology users (equivalent semantic access, stable focus, responsive controls); people whose secrets are entered (bounded local custody); target application owners (retain semantic acceptance, authentication, administration and apply authority); maintainers/contributors (inspectable owners, independent tests, usable intent tooling); release stewards and static-host operators (distinct signing/hosting duties); downstream recipients and MIT redistributors (durable provenance, preserved third-party terms).

## I-VSD Principles And Domains

Amanah (custody and authority ownership), Sidq (truthful probe/save/platform claims), Adl (supported-language and assistive access), La Darar (preventing stale disclosure/data loss), Rights of People (consent and contribution preservation), Promise-Keeping (maintained boundaries and transparent migration), Ihsan (maintainability and evidence beyond surface conventions). Domains: Strategic, Design, Technical, Operational, Governance, Evaluation. No payment/riba, moderation, ranking, AI decision or federation change proposed. Avoiding Spying served by no-telemetry/answer-bearing-transport boundary.

## Validation Gaps

No builds, tests, Browser/native product operations, Git checks or external research performed for this revalidation beyond what the review report already captured. Exact affected payloads, new API boundaries, every CLI route, race outcomes and installed/published behavior remain unverified. Native probes continue to run through instrumented clients, not standalone files. Published Browser custody, peak measurements, device, AT and participant evidence remain open (IVSD-F006).

## Escalation Needed

| Gate | Accountable authority | Applies before |
|---|---|---|
| Implementation authority and revision freshness | Parent owns triad reconciliation; changed bytes require updated identities and revalidation. | Use of reviewed implementation contract |
| Actual-host qualification | Native/client and Host owners verify supported operations, published static assets, documented limits. Unsupported protection fails closed. | Host-specific support/release claims |
| Accessibility and stakeholder qualification | Accessibility owner and participant coordinator arrange actual AT/device/locale journeys. | Broad accessibility/usability claims |
| Release authority | Authorized steward establishes Configurator-specific custody, signer promotion, revocation, distribution approval. | Signed publication or trust activation |
| Religious-legal boundary | Qualified scholarly authority for any contested religious-legal assertion; none adjudicated here. | Any religious-legal product/compliance claim |

Missing external access is a gate for the affected claim, not grounds to remove required work or block independent credential-free mechanisms.

## Evidence Reviewed

- `dev/report/configurator-architecture-code-quality-review-2026-12-08.md` (evidence source; 40+ findings).
- Triad: `dev/active/configurator-architecture-quality-remediation/{context,plan,tasks}.md`.
- Target guidance: `AGENTS.md`, `PROJECTS.md`, `docs/internal/*`.
- Sibling triads: SecretKit `architecture-quality-remediation`, Event `named-argument-readability-refactor` (patterns only, no code porting).

## Planning Handoff

- **Workstream:** `configurator-architecture-quality-remediation`.
- **Status / disposition:** `current` / `plan-aligned`.
- **Findings and mitigations:** IVSD-F001→IVSD-M001; F002→M002; F003→M003; F004→M004; F005→M005; F006→M006; F007→M007; F008→M008. All remain accepted, not resolved.
- **Required mappings:** each finding maps to plan requirements and phase tasks (see per-finding "Maps to").
- **Escalations required before:** actual-host qualification, accessibility/stakeholder qualification, release authority, religious-legal boundary (see Escalation Needed).
- **Refresh triggers:** changed provider authority, consent/retention/export, locales/accessibility/hosts, telemetry/network/cache policy, dependency/licensing, or any mapped mitigation/scenario/task outcome. Wording/status-only updates do not invalidate this revision.