# Provider responsibility during the Configurator architecture migration

Last Updated: 2026-12-13 Europe/Brussels

## Review Metadata

- Mode: planning
- Subject: Preserving operator control as client, catalogue and delivery boundaries change
- Workstream: configurator-layered-architecture
- Report kind: Provider-responsibility planning assessment
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-13
- Reviewed input: configurator-layered-architecture, baseline `ab59f5a9ba0e1de844923186853b8f672403855d`, report SHA-256 `c987c01fb27b34d04a0babe613b8230fa88d957d5d763389e455f0a6300a02c7`
- Supersedes: none. This is separate from the archived quality remediation.
- Assessment revision: CLA-IV-2
- Reviewed triad: CLA-2, local files fingerprinted under Evidence Reviewed
- CTO review: Rechecked against the revised implementation sequence on 2026-12-13
- User approval: Implementation requested in the current checkout. No release authorization.

## Executive Summary

The completed plan assigns all six mitigations to observable scenarios and concrete work. The assessment is current for the named inputs and supports review of the proposed design. Each finding remains open for execution evidence. Plan alignment does not establish approval, successful deployment or an operational outcome.

A new folder structure must leave the operator in control of private values and the actual effects of a save. Moving an operation out of a window can help it finish safely. It can also let a late callback affect somebody else's newly opened workspace. Separating public assets can remove unintended distribution while creating a stale-content risk. The provider controls both choices.

Require distinct owners for accepted edits, access to the operating system, public catalogue delivery and outcome reporting. Test the boundaries with synthetic data before relying on them. All findings below are design risks or evidence gaps. None alleges an observed disclosure. The review assesses planning coverage only. No user approval or runtime qualification follows.

## Scope

The revised architecture report is the intake. It covers the four local clients, public assets, a dedicated local worker, static host, generated catalogue, native publication, build and release evidence, and contributor experience. The user selected a long-term role-based layout and allows breaking changes. The provider cannot grant target acceptance, dictate a self-hoster's infrastructure or obtain credentials through this work.

## Claim Boundary

The principles below are a selected Sunni ethical lens for software design. This assessment is neither a religious ruling nor legal advice or certification. Source observations establish mechanisms. Test names indicate intended evidence. Archived results have their own revisions. No interview, operational audit or scholarly validation was performed.

## Findings

### IVSD-F001 — A replacement workspace must never inherit earlier authority

**Open, high. Privacy and agency risk.** An operator might revoke consent during an import or unlock, then open a second file. An app-lived coordinator could retain private bytes or accept the first result in the new editor. Stewardship of an entrusted secret (amanah) requires the provider to control adoption, disposal and observable sinks. The shared form, browser lifetime and dedicated worker have different authority checks. E1–E2 show the separation in source. No new runtime evidence exists.

**IVSD-M001.** Presentation and Browser owners must bind each completion to the current workspace, revision, consent and operation, retire older capabilities and release owned buffers after borrowers finish. Deny private data in URLs, public storage, service-worker messages, diagnostic output and requests. Verify with held completions, two workspaces and inspection of a real published session. Changes to consent, retention or remote processing require renewed review.

### IVSD-F002 — A failed or cancelled command may already have written a file

**Open, high. Safety and truthful disclosure risk.** An operator who trusts an inaccurate cancellation message could retry an installation or miss an existing file. Truthfulness (sidq) and prevention of harm apply to process output as well as a visual receipt. The provider controls preparation, the commit barrier and how unknown outcomes are described. E3 identifies the existing evidence path. A synthetic completion cannot attest real host permissions.

**IVSD-M002.** Artifacts and native clients must protect create-only writes, retain installed and unknown results independently of UI retirement, refuse unsafe destinations and never imply ordinary fallback. Compare a competing writer, cleanup failure, partial bundle and abandoned UI with physical file outcomes. Require separate evidence before broadening platform support.

### IVSD-F003 — Public discovery must remain optional and honest

**Open, high. Integrity and choice risk.** A self-hoster could choose a stale definition after a catalogue source was removed, or read a publisher label as an endorsement. Fair dealing and transparency require the provider to distinguish discovery from trust and preserve direct local use. E4 traces the current generated resource and its consumers. Actual impact of a changed build input has not been measured.

**IVSD-M003.** Catalogue and packaging owners must test deletion, substitution, pinned revision conflicts and missing resources. Preserve direct open and the prior admitted identity. Require verified public resources only in intended packages. No credentials, ranking privileges, implicit fetches or certification claims. A change to curation, ranking or source authority reopens this assessment.

### IVSD-F004 — Batch automation must retain the same meaning as interactive preparation

**Open, high. Reliability and agency risk.** Removing a form from the CLI could silently turn an omitted value into an empty literal or count a deferred secret as complete. People affected include administrators and users of the downstream application. Care in entrusted work (ihsan) requires consistent meaning even when implementing different interaction models. E1 and E5 establish the current difference between parsing and accepting edits. Equality of future outcomes is unproven.

**IVSD-M004.** Core and CLI owners must test independently authored strict and draft vectors, unsupported input, explicit dialect, bounded output and cancellation before removing the form route. Keep one grammar and one semantic owner. No target execution, automatic secret retrieval or authority to install on a remote host follows. A deliberate semantic change requires a new owner decision and review.

### IVSD-F005 — Users must still be able to understand and control an operation

**Open, medium. Inclusion and dignity risk.** A person using a keyboard, translated UI or assistive technology may lose the current editor, hear duplicate announcements or miss a blocked operation after control and presenter moves. Fair treatment (adl) calls for an operable recovery path. E6 establishes the focus, window and view contracts. No participant study or assistive-technology qualification was supplied.

**IVSD-M005.** Client owners must verify focus and caret continuity, visible reasons for refusal, keyboard-only completion, dialog return, masked fields and accessible status across supported contexts. Exercise both browser directions, a constrained terminal and a real Desktop host. Keep limitations explicit, especially where a headless check does not exercise a native control.

### IVSD-F006 — Build and release evidence must describe what was actually checked

**Open, high. Accountability and self-hosting risk.** A maintainer can unintentionally accept a build whose new project was absent from evidence or whose worker was never verified. Sidq requires accurate support claims. The provider controls test evidence admission, tool capture and the release boundary. E7–E8 include a historical worker refusal and incomplete native-host coverage, with no current proof of closure.

**IVSD-M006.** Engineering owners must reject missing, stale and substituted evidence, prove the added test owner can report results, and keep source checks, ordinary packages, capture, host qualification and signing distinct. Use safe codes and synthetic fixtures. A missing receipt is a blocked claim. It never grants permission to bypass verification, activate trust or publish.

## Recommendations

Adopt the six mitigations as implementation constraints. Keeping all catalogue data in the shared editor would simplify wiring but impose its build inputs on users who never use discovery. Duplicating the CLI validation rules would shorten the migration but create two owners of the meaning of an answer. UI-only cancellation hides a possible write. Broadening build trust to accommodate an unknown tool would reduce the value of the evidence. Reject these shortcuts.

## Stakeholders

Operators control source choice, secret consent and export. Automation authors need accurate machine outcomes. Keyboard and assistive-technology users need usable recovery. Publishers and self-hosters need public provenance and accurate limitations. Downstream users can suffer from a mistaken output. Maintainers own regression detection. The target application alone validates and authorizes application of the result. These are inferred needs, not interview findings.

## I-VSD Principles And Domains

Amanah informs custody and lifetime. Sidq informs diagnostics, delivery and release claims. Adl informs interaction access. Ihsan and prevention of harm inform consistent preparation and protected installation. Product strategy, distribution, UX, data, architecture, governance, support and evaluation are relevant. Local portability and self-hosting remain in scope. No new AI, moderation, ranking, paid placement, payments, monetization, tenancy or federation decisions are introduced. A business-model change would require new evidence.

## Validation Gaps

Prove each mitigation with its assigned scenario. No implementation or measured accessibility, build-time, memory or package improvement exists yet. The earlier capture refusals and unavailable host observations must stay distinguishable from future regressions.

## Escalation Needed

No religious-legal determination is needed to plan these engineering controls. Seek qualified Sunni scholarly review before making any religious permissibility or certification claim. Refer licensing and distribution changes to the Steward and appropriate qualified counsel. Return changes in consent, trust, deployment, custody or acceptance semantics to the user before widening scope. Block unsupported release claims pending the relevant technical evidence.

## Evidence Reviewed

The implementation triad is local working memory at `dev/active/configurator-layered-architecture/`. These SHA-256 values bind the original planning handoff. Execution status updates by themselves do not change provider responsibilities.

| Reviewed local file | SHA-256 at planning handoff |
|---|---|
| `configurator-layered-architecture-plan.md` | `32583d0f33ec81b0d0fc69cdd26d2fab82d0e0ea1383a156e4b60463e833322d` |
| `configurator-layered-architecture-tasks.md` | `3fbc18f078a12b32b6f928a2e7918d92e9257cc7b6573e7d15f1c211e5e3961f` |
| `configurator-layered-architecture-context.md` | `aeec5dcab5e1fa9f0de63975d147907b5ccfdbf72c648e6a550e52177aac0dd5` |

| ID | Evidence and level |
|---|---|
| E1 | [Presentation lifetime](../../src/Configurator.Presentation/Forms/DefinitionFormModel.Lifetime.cs) and [ownership decision](../../docs/internal/adr/ADR-domain-vocabulary-and-workspace-ownership.md), source and design |
| E2 | [Launch contract](../../docs/internal/LAUNCH_CONTRACT.md), [dedicated session](../../src/Configurator.Browser.Worker/Profiles/ProfileWorkerSession.cs) and [channel](../../src/Configurator.Browser/wwwroot/js/profile-worker-host.js), source and policy |
| E3 | [Bundle publication](../../src/Configurator.Artifacts/Publication/ProtectedArtifactBundlePublisher.cs), [command ledger](../../src/Configurator.Cli/Execution/Results/CliOutcomeLedger.cs) and [Desktop settlement tests](../../tests/Configurator.Desktop.Tests/Lifetime/DesktopPublicationLifetimeTests.cs), source and specified cases |
| E4 | [Resource build](../../src/Configurator.Catalog.Embedded/Configurator.Catalog.Embedded.csproj), [provider](../../src/Configurator.Catalog.Embedded/EmbeddedDefinitionStoreProvider.cs), [package checks](../../tests/Configurator.Architecture.Tests/Packaging/BrowserStorePackageTests.cs), source |
| E5 | [Local command](../../src/Configurator.Cli/Execution/Handlers/Artifacts/CliLocalPreparation.cs), [local admission](../../src/Configurator.Presentation/Policies/EnvSchemaWorkspaceAdmission.cs) and [Core preparation](../../src/Configurator.Core/Artifacts/DefinitionPreparationSession.cs), source |
| E6 | [Desktop composition](../../docs/internal/adr/ADR-desktop-workspace-composition.md), [terminal lifetime](../../src/Configurator.Terminal/Lifetime/TerminalWorkbenchLifetime.cs), [Browser UI](../../docs/internal/BROWSER_UI.md), contracts and source |
| E7 | [Evidence emitter](../../.ci/scripts/prepare-test-evidence.cs), [CI](../../.github/workflows/build-test.yml) and [capture owner](../../eng/configurator/Configurator.BuildCapture/Tasks/CaptureSession.cs), source |
| E8 | [Packaging](../../docs/internal/PACKAGING.md) and [project map](../../PROJECTS.md). Local December 12 follow-up in `dev/backlog/README.md` records unsealed Worker and Windows/macOS evidence gaps. Historical only. |

### Revalidation for implementation

The 2026-12-13 review used CLA-2 before task status edits. The plan SHA-256 was
`070975894fe0e3c64fc041ac81a062d033c63dcbe3b66ab3f512a890426fea4b`
and the checklist SHA-256 was
`adf6c18a51787bac207a44ba7ba7aac71a49da89ab788839b854bdc3c9e93efd`.
The original fingerprints above retain the initial handoff.

The revised order tests stale delivery before product migration and admits
the evidence owner before suite discovery. Both strengthen existing controls.
The installed-file reporting duty, direct local opening, strict versus deferred
batch outcomes, accessible recovery, and requirement for independent package
and host evidence still apply. No new stakeholder, default, consent authority,
external processor or release permission was introduced. All six mappings
remain actionable. This is planning alignment only.

## Missing Evidence

No field feedback, scholarly review, deployment audit, new package captures, hardware measurements or independently reproduced acceptance results were supplied. No claims of physical memory erasure, universal accessibility or verified production readiness.

## Context Inventory

One shared technical intake at the named revision, the revised local report under `dev/report/`, the source owners above, current repository constraints and the user's stated preference for long-term role-based organization. Local working documents can be absent from another clone. No private inputs, external implementation source or participant data were retained.

## Planning Handoff

- Workstream: configurator-layered-architecture
- Status: current
- Reviewed input: CLA-2 plan §§3, 5–7, 9 and 14–15, implementation tasks and resume context, plus E1–E8
- Findings and mitigations: IVSD-F001 → IVSD-M001, IVSD-F002 → IVSD-M002, IVSD-F003 → IVSD-M003, IVSD-F004 → IVSD-M004, IVSD-F005 → IVSD-M005, IVSD-F006 → IVSD-M006
- Required plan mappings: all six pairs are covered in CLA-2 §9. The table below highlights the decisive test for each pair.
- Escalations required before: no planning escalation. Reopen material responsibility changes before implementation. Missing host or provenance evidence blocks the corresponding claims before release.
- Refresh triggers: changed goals, stakeholder population, privacy defaults, consent, deletion, distribution, platform support, source selection, access, mappings, authority, substantive plan rewrite or evidence contradicting a finding.

| Pair | Revalidation against scenarios and ledger | Disposition |
|---|---|---|
| IVSD-F001 / IVSD-M001 | S02, S11, S14–S15. TASK-R.1, TASK-2.1, TASK-10.1, TASK-13.1 and TASK-14.1 challenge adoption after retirement, disclosure and delayed work. | Mapped. Verify real sinks. |
| IVSD-F002 / IVSD-M002 | S08, S10, S12–S13. TASK-7.1, TASK-9.1, TASK-11.1 and TASK-12.1 require receipts to survive physical installation and UI invalidation. | Mapped. Require host evidence. |
| IVSD-F003 / IVSD-M003 | S04–S05, S09. TASK-4.1, TASK-5.1 and TASK-8.1 challenge missing assets, removal, identity conflict and independent open. | Mapped. Require actual packages. |
| IVSD-F004 / IVSD-M004 | S07–S09. TASK-6.1, TASK-7.1 and TASK-8.1 require independent inputs and expected results before removing old paths. | Mapped. Require parity evidence. |
| IVSD-F005 / IVSD-M005 | S12–S15, S17. TASK-11.1, TASK-12.1, TASK-14.1 and TASK-16.3 require keyboard and focus checks and explicit support limits. | Mapped. Preserve access limits. |
| IVSD-F006 / IVSD-M006 | S01, S03, S06, S16–S17. TASK-1.1, TASK-3.1, TASK-4.1, TASK-5.1–5.4, TASK-15.1 and TASK-16.1 challenge admission, ownership and missing evidence. | Mapped. Independent sealing remains open. |

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-13 | None | draft | Architecture migration intake | E1–E8 and the revised report |
| 2026-12-13 | draft | current | Revalidated provider responsibilities after writing CLA-1 | All six pairs mapped to observable scenarios and concrete tasks. Disposition plan-aligned. |
| 2026-12-13 | current | stale | CLA-2 revised the order of custody and evidence controls | CLA-IV-1 applied to CLA-1. |
| 2026-12-13 | stale | current | CLA-IV-2 checked all six pairs and their new prerequisites | Plan-aligned for CLA-2. Execution evidence remains separate. |

### Local implementation observations · 2026-12-13

The assessment above records the planning inputs. The following observations
come from the implementation checkout. See the [verification record](../../docs/internal/OPERATIONS.md#layered-client-verification-2026-12-13).

- F001 and F003. The offline Chromium trials at root and a configured subpath
  checked canonical catalogue selection and revocation after decrypting a
  synthetic profile. Re-consent did not revive the old capability.
- F002 and F004. Actual Linux CLI, Desktop and Terminal runs exercised bounded
  outputs and protected creation. The distinct unknown installation result
  prevents an unconfirmed file from being reported as untouched.
- F005. Automated English and Arabic interaction checks cannot represent
  people using assistive hardware. Two pre-existing dark-theme readability
  issues and outstanding timing limits restrict accessibility claims.
- F006. Both real capture attempts declined to seal the Worker publication.
  Neither local package tests nor synthetic checks establish publisher trust.
