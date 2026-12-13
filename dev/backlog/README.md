# Configurator Engineering Backlog & Execution Roadmap

> **Audience:** Maintainers | Contributors | AI agents
> **Status:** Current triage index across backlog documents (`dev/active/` is reserved for currently promoted plans)
> **Last Verified:** 2026-12-12 (archive routing only)
> **Review basis:** Archived task ledgers and recorded verification results. Baseline Group 1–5 inventory verified 2026-11-24.
> **Baseline Commit:** `6996800` (`main`, after Group 1 `browser-launch-readiness` Phases 1–6 archived to `dev/zarchive/`)
> **Archived Workstreams:** See [remaining gates from archived workstreams](#remaining-gates-from-archived-workstreams). Archival does not close verification, history or release gates.

This index organizes every file in `dev/backlog/` so contributors never lose track of priority order, cross-file clusters, already-completed work, or external blockers. Most individual backlog notes predate November 2026 implementation waves (`configuration-experience-unification` Waves 1–2 and `browser-navigation-separation`) and therefore contain resolved or superseded sections alongside genuinely open deliverables.

Use this page to pick the next coherent workstream. Do not treat a backlog note as an active execution plan or repository policy; execution belongs in `dev/active/<task-name>/` and must obey [`AGENTS.md`](../../AGENTS.md), [`PROJECTS.md`](../../PROJECTS.md), and [`docs/internal/STATUS.md`](../../docs/internal/STATUS.md).

---

## Priority Queue: Recommended Execution Order

Tackle open local Linux work in this dependency-driven order (**Group 1 -> Group 5**), while leaving hardware-locked and demand-triggered work deferred until their gates are met.

### Group 1 — Browser Static Launch, Security Ops & Qualification Closure (`COMPLETED & ARCHIVED 2026-11-23`)
- **Archived Workstream:** [`dev/zarchive/browser-launch-readiness/`](../zarchive/browser-launch-readiness/browser-launch-readiness-plan.md) (`Completed: 2026-11-23 Europe/Brussels`; commits `e19a4e5`..`6996800`)
- **Qualification, Decision & Residual Records:** [`docs/internal/releases/browser-v1-qualification.md`](../../docs/internal/releases/browser-v1-qualification.md), [`docs/internal/adr/ADR-browser-coolify-static-image.md`](../../docs/internal/adr/ADR-browser-coolify-static-image.md), [`dev/_journal/domains/browser-production-readiness.md`](../_journal/domains/browser-production-readiness.md), [`browser-launch-residual-gates.md`](browser-launch-residual-gates.md).
- **Delivered:**
  1. Static Host routes (`/settings`, `/settings/{section}`, `/explore/{id}`, `/healthz`), genuine HTTPS Brotli/Gzip (`EnableForHttps = true`), curl-free loopback-fenced `--healthcheck` + Docker `HEALTHCHECK`, repaired `Dockerfile.dockerignore` + zero-Docker & zero-SecretKit/Playwright `StandaloneArchitectureTests` guards (`31/31`), Store CI unversioned schema fix, and `SDK 10.0.404` docs parity (`e19a4e5`, `4e5334c`).
  2. Retryable offline service-worker init + clean-entry cache-eviction recovery, zero-shim `BrowserOfflineRetentionStatus`, WCAG 2.2 AA `/open` selective retained deletion with APG focus continuity, and atomic `32 MiB` `BrowserDefinitionRegistry` canonical-byte cap preserving `4,096` conflict pins (`400323a`).
  3. All-5-shape schema-safe nested `answer-conflict` projection from Core through Presentation `ImportAutofillSchema`/`ExplainImportSchema` into Browser Compare & Autofill, plus concise `en`/`ar` hosted-code/extension custody disclosure beside `#secret-consent` and `/help#custody` (`683b577`, `CHG-01M84PQCD72QG5CE1AZWZCXX8S`).
  4. Scheduled weekly read-only full-repo `.github/workflows/advisory-audit.yml`, Steward-confirmed `SECURITY.md` disclosure policy + Browser Host CSP restored to scope, and Coolify exact-digest rollback runbooks (`674269a`, `a771e4c`, `CHG-01M84Q16ZNBE1ZRCQA6WYPWXCW`).
  5. Unified `eng/configurator/Configurator.BrowserQualification` (`Microsoft.Playwright` `1.65.1`, MIT, `97` license pairs verified, `13/13` `--self-test`), hardened unified container (`sha256:9eb64f06533d...`, `BrowserHostPolicyTests` `40/40`), live `Q01–Q16` passing **`32/32`** on Chromium & Firefox (`ValidateSupportQualification.cs` exit `0`), and `36/36` core CDP cohorts + `4/4` `1x` `QF01` passing (`96f9240`, `395b890`).
- **Residual Open Follow-Ups (explicitly kept open):** Track A (`4x` `QF01` and extended-scale tail outliers) was empirically **closed on `2026-11-24`** inside `ecosystem-dogfooding-cli-and-perf` (`56/56` cohorts exit `0`, `8/8` `QF01` pass). Only Track B external human/hardware release gates remain open (physical screen-reader/braille `en`/`ar`, manual `200%`/`400%` zoom, physical macOS/iOS Safari, live Coolify HTTPS edge).

### Group 2 — Ecosystem Dogfooding: Upstream Event `0.0.1` Delivery, Grafana Runtime Proof & CLI Maintainer Polish (`ARCHIVED — HISTORY AND EXTERNAL GATES OPEN`)
- **Archived triad (includes Group 1 Track A `4x` performance tail):** [plan](../zarchive/ecosystem-dogfooding-cli-and-perf/ecosystem-dogfooding-cli-and-perf-plan.md), [tasks](../zarchive/ecosystem-dogfooding-cli-and-perf/ecosystem-dogfooding-cli-and-perf-tasks.md), [context](../zarchive/ecosystem-dogfooding-cli-and-perf/ecosystem-dogfooding-cli-and-perf-context.md), [I-VSD](../../islamic-value-sensitive-design/workstreams/i-vsd-ecosystem-dogfooding-cli-and-perf.md).
- **Decision & Durable Journal Records:** [`docs/internal/adr/ADR-configuration-experience-and-answer-authority.md`](../../docs/internal/adr/ADR-configuration-experience-and-answer-authority.md) (`Accepted 2026-11-24`), [`dev/_journal/domains/configuration-experiences.md`](../_journal/domains/configuration-experiences.md), [`docs/internal/releases/browser-v1-qualification.md`](../../docs/internal/releases/browser-v1-qualification.md#7-track-a-4x-performance-tail-closure-addendum-2026-11-24).
- **Recorded local delivery (`Phases 1–7`, 2026-11-24; see the ledger for scope and exclusions):**
  1. **Browser `4x` Track A Closure:** Single-pass cooperative `DefinitionPreparationSession` + `ZeroingByteBufferWriter` + precomputed `DefinitionNode` metadata + two-phase Review hydration (`MeasureInteractiveWork.cs` `56/56` exit `0`, `QF01` `8/8` `passed: true` on rebuilt container `sha256:6f56bbed3df0...`).
  2. **Core Authoring Engines & Canonical `0.0.1` CLI:** Value-safe numeric parser coordinates (`line`/`column`/`byteOffset`), `G12` conditional & enum-choice linter, semantic `DefinitionRevisionComparison`, bounded data-only `DefinitionFixtureRunner` (`schemas/configurator-fixtures.schema.json`), clean breaking removal of `env` / `catalogue show` / `artifact open|format|export|preview` / `definition schema`, addition of `--version`, `info`, `schema list|export`, `definition describe|diff|test`, `doctor --require`, and `artifact bundle-create --draft`, regenerated CLI schema/reference/ratchets, updated portable `skills/configurator-integrate/`, and outside-checkout `CliInstalledAdoptionTests` (`421/421` CLI tests, `994/994` Core tests).
  3. **Delivery Verifier & Auditable Store Evidence:** Generic unsigned `eng/configurator/DefinitionDelivery.cs` (`D1`, `--self-test` exit `0`), `P31` bounded Store `conformance` evidence (`format-only | fixture-verified | target-runtime-verified`) in `BuildDefinitionStore.cs` (`67/67`), Presentation, and Browser Store UI (`BrowserDefinitionStoreTests` `20/20`).
  4. **Upstream Event `0.0.1` Rev `8` & Grafana OSS `13.2.2` Docker Proof:** Event rev `8` (`0` `G12` bilingual advisories, `20` first-party local CSPRNG secrets / `13` third-party `existing`, unified family `f79259e8-...`, immutable `releases/1..7.json` + `8.json`, 3-way & `10/10` cross-repo `cmp` parity with sibling `../Event` `9/9` + `6/6` MTP suites, zero Event build dependency); Grafana OSS `13.2.2` live transient Docker proof (`grafana/grafana@sha256:ac461fb352ab...`, `/api/health` HTTP `200`, verified `.env` + Graphite datasource) and logo-free MIT `store/grafana-oss/` promotion (`3` bundled Store projects, `BrowserStorePackageTests` `2/2`, `DependencyNoticeTests` `2/2`).

### Group 3 — Cross-Client UI/UX & Terminal Pre-Freeze Polish
- **Combines across:** [`browser-navigation-separation-context.md`](../zarchive/browser-navigation-separation/browser-navigation-separation-context.md) (line 72), [`browser-ui-ux-redesign-followups.md`](browser-ui-ux-redesign-followups.md) (Slice A `S18`/`S27`, `S04`), [`configuration-experience-plan-coverage-gaps-2026-11-15.md`](../report/configuration-experience-plan-coverage-gaps-2026-11-15.md) (`G02`, `G03`, `G05`, `G11`), and [`terminal-hardening-follow-ups.md`](terminal-hardening-follow-ups.md) (Rows 1–3, 5–7).
- **Concrete scope:**
  - **Browser UX:** Implement `<= 47.5rem` mobile full-screen section-index drill-down ([`DESIGN.md`](../../src/Configurator.Browser/DESIGN.md), line 64); reduce [`ConfigurationNavigation.razor`](../../src/Configurator.Browser.Workspace/Components/Navigation/ConfigurationNavigation.razor) multi-badge clutter and surface `HasNewlyRelevantSettings` ([`SectionStatusProjection.cs`](../../src/Configurator.Presentation/Projections/SectionStatusProjection.cs)); surface `AvailableOptionalCount` and `HiddenOptionalTitles` in `ConfigurationConfigurePanel.razor` & `ConfigurationField.razor`; add custom-theme contrast failure rejection (`S18`), persisted `textScale`/`motion`/`layout`/`detail` + **Reset presentation** (`S27`), non-shifting short inline help (`S04`), and remove stale combobox text in `DESIGN.md` line 136.
  - **Terminal UX & Hardening:** Replace [`TerminalWindow.cs`](../../src/Configurator.Terminal/Views/Windows/TerminalWindow.cs) Configure stage's one-field-at-a-time 24-button wrap with a scrollable section field list (`G11`); surface `HasNewlyRelevantSettings` & `HiddenOptionalTitles`; enforce 64 MiB aggregate local registry byte cap in `TerminalDefinitionSelection.cs`; add `--output-directory` & `--culture en|ar` (`TerminalProgram.cs`, `TerminalApplication.cs`); support `StringInfo` grapheme-cluster deletion in `TerminalSecretBuffer.cs`; add missing `_` mnemonics & strict non-fallback AR parity tests; create an automated `eng/configurator/` real-PTY harness; benchmark/cache `TerminalFieldEditor.Slots`.

### Group 4 — Next Product Horizon: Shared Core Extractions, `SecretKit` Pilot, Declarative `.NET` Probes & Connected Self-Hosted Apply
- **Combines across:** [`universal-configurator-followups.md`](universal-configurator-followups.md), [`declarative-connectivity-probes.md`](declarative-connectivity-probes.md), accepted ADRs ([`ADR-secret-store-integration-and-credential-sources.md`](../../docs/internal/adr/ADR-secret-store-integration-and-credential-sources.md), [`ADR-self-hosted-connected-browser-and-public-static-boundary.md`](../../docs/internal/adr/ADR-self-hosted-connected-browser-and-public-static-boundary.md), [`ADR-encrypted-local-profiles-and-target-apply.md`](../../docs/internal/adr/ADR-encrypted-local-profiles-and-target-apply.md)), and [`cross-platform-feature-completeness-roadmap.md`](cross-platform-feature-completeness-roadmap.md) (`P09`–`P13`, `P43`, `P44`, `P32`–`P41`).
- **Start only after Groups 1–2:** Zero code exists for the connected/provider/probe features below:
  1. Extract `DefinitionPublicPointer` + `NativePublicDefinitionSource` + **`configurator://` Browser->native handoff** (`P44`); extract `DefinitionArtifactComparison` (`P09`) & `DefinitionImportRequest` (`P10`) from CLI into Core to complete `P11`–`P13`; extract `BrowserArtifactBundleExport` ZIP composer to Core + add Browser `showSaveFilePicker` (`P43`).
  2. Implement **Infisical via ISLAMU SecretKit** (Universal Auth) pilot on Desktop & Terminal -> Azure Key Vault -> OIDC.
  3. Implement **declarative pure-.NET live connectivity & endpoint verification probes** (`Configurator.Probes`: `tcp-tls`, `grpc-check`, `http-discovery`, `smtp-handshake`) on **CLI (`verify --machine`), Terminal & Desktop only** (explicit click/command, closed data-only definition vocabulary, zero external CLIs, permanently excluded from ISLAMU public & static Browser packages; static Browser offers only zero-network copyable secret-free local verification hints / `configurator://` handoff; optional/later inside self-hosted `ConnectedHost`).
  4. Build separate `Configurator.Browser.ConnectedHost` + reviewed Coolify/vault delta apply (`PATCH /api/v1/applications/{uuid}/envs/bulk`) and optional later allowlisted probes, preserving [`Configurator.Browser.Host`](../../src/Configurator.Browser.Host/Program.cs) as a strictly static GET/HEAD image.
  5. Reconcile `P32`–`P37` raw invalid-draft checkpoints explicitly with delivered `.cfgvault` JWE profile UX before implementing checkpoints or `<= 8` multi-workspace tabs (`P38`–`P41`).

### Group 5 — Independently Actionable Linux Packaging, Release Dry-Runs & Captured Custody
- **Combines across:** [`desktop-installable-packages.md`](desktop-installable-packages.md) (Phase 4 Linux), [`desktop-governed-release-downloads.md`](desktop-governed-release-downloads.md) (local dry-run/CI portions), [`cli-public-authoring-custody.md`](cli-public-authoring-custody.md) (Increment 2 / `QF03` / `P23`).
- **Can run anytime on Linux x64:**
  - Resolve AppImage `NOASSERTION` legal/licensing terms and implement `Configurator.DesktopPackages.proj`, `.deb`/`.rpm`/AppImage/SemVer Arch/portable `.tar.gz`, AUR `islamu-configurator-desktop-bin` + `.SRCINFO`, `DesktopPackagingContractTests`, and distro container `DesktopPackageTests`.
  - Implement `eng/configurator/ReleaseDesktopAssets.cs`, inert-transport `DesktopReleaseAssetPolicyTests.cs`, `build-test.yml` Xvfb `Configurator.Desktop.NativeHost` checks, draft `.github/workflows/release-desktop.yml` (`validate-action-pins.cs`), and un-quarantine `TrustedVerifierPackagingTests` / `ReleaseCandidateVerificationTests` (`candidate_input_invalid` in [`OPERATIONS.md`](../../docs/internal/OPERATIONS.md), line 2711).
  - Implement Linux captured-handle / kernel-locked root custody in `src/Configurator.Artifacts/PublicDefinitions/` replacing lexical paths in `DefinitionSourceFiles.cs` & `DefinitionSchemaSourceFiles.cs` (`QF03` / `cli-public-authoring-custody.md` Inc 2).

---

## Remaining Gates from Archived Workstreams

These are follow-up notes, not promoted execution plans. Each links to its archived plan, context and task ledger.

| Follow-up | Open scope |
|---|---|
| [Architecture remediation](#architecture-remediation-follow-up) | Browser Worker build provenance and native evidence for protected-write refusal |
| [Desktop SukiUI adoption](desktop-sukiui-adoption-followups.md) | `TASK-1.3` distribution clearance, RID/package and accessibility qualification, separate baseline failures and conditional history |
| [Ecosystem dogfooding, CLI and Browser performance](ecosystem-dogfooding-cli-and-perf-followups.md) | Phase 7 recorded-history preflight, conditional Configurator/Event history, Browser Track B and external adoption evidence |
| [Browser UI/UX polish](browser-ui-ux-polish-followups.md) | `POST-1` published Browser, `POST-2` human assistive technology, scoped exit caveats and seven conditional history packets |
| [Desktop operator workbench](desktop-operator-workbench-followups.md) | Operator-host recovery, full visual/AT evidence, usability and performance, merge, distribution and conditional history |

### Layered clients follow-up · 2026-12-13

The [verification record](../../docs/internal/OPERATIONS.md#layered-client-verification-2026-12-13)
separates local implementation from outstanding qualification. The Linux
shortcut and picker defects were reproduced and repaired.

| Open boundary | What can close it |
|---|---|
| [Worker build provenance](../../docs/internal/PACKAGING.md#independent-profile-worker-publication) | Observe the separate SDK task hosts and commands, then seal and independently verify the complete graph. See the local `browser-worker-build-provenance.md` for the task inventory and blocked acknowledgement. |
| [Browser latency](browser-interaction-performance-followups.md) | Use the same payload and fixtures on a quiet reference machine. Investigate the 4× wide nested object return to Configure first. Preserve both full attempts. |
| Human and device checks | Verify zoom, focus and assistive technology in both languages and test physical Safari devices. The edge and rollback drill in local `browser-launch-residual-gates.md` requires deployment authority. |
| [Native hosts](configurator-native-host-evidence.md) and [Desktop qualification](../../docs/internal/DESKTOP_CLIENT.md) | Retain real Windows and macOS refusal results and Linux Arm64 evidence. Check provider-owned Arabic picker labels when localization is available. The local `desktop-platform-qualification.md` and `desktop-sukiui-adoption-followups.md` retain the host and picker details. |

### Architecture remediation follow-up

Archived on December 12, 2026 under
`dev/zarchive/configurator-architecture-quality-remediation/`. The local
`plan.md`, `context.md` and `tasks.md` record 5,201 passing results and
39 of 41 acceptance items checked. The two unchecked items preserve the
limits of the available evidence.

The earlier `candidate_input_invalid` release fixture failure recorded in
`OPERATIONS.md` is resolved locally. All 516 release engineering cases have
passing evidence across retained runs and targeted reruns.

- **Browser Worker provenance remains open.** The full capture rejected
  17 task starts. Bind the SDK task hosts, JSON factories, compression and
  WebAssembly commands to verified inputs, outputs and completion receipts.
  Require a sealed and independently verified Worker graph before claiming
  complete provenance. See the [packaging contract](../../docs/internal/PACKAGING.md)
  and the local checklist in `dev/backlog/browser-worker-build-provenance.md`.
- **Native refusal evidence remains open.** Run the [existing CI matrix](../../.github/workflows/build-test.yml)
  on Windows and macOS. Retain the results for
  `HostAvailabilityDoesNotInferWindowsOrMacProtection`, including refusal
  at preparation and commit with no files created. This is separate from
  [enabling protected saves on additional hosts](configurator-native-host-evidence.md).
- **Historical baseline limitation.** Four original source files remain
  unavailable. The current measurements stand separately. Reopen historical
  reconstruction only if the missing files can be recovered by digest.

## Earlier Backlog & Report Inventory (Baseline 2026-11-24)

### Active & Actionable Backlog Files (`dev/backlog/*.md`)

| Backlog File | Status (working tree post-`6996800`) | Already Done / Superseded | Open Work & Group |
|---|---|---|---|
| [`browser-launch-residual-gates.md`](browser-launch-residual-gates.md) | **Partial (Track A Closed)** | Track A empirically closed `2026-11-24` (`56/56` cohorts exit `0`, `8/8` `QF01` pass on `sha256:6f56bbed3df0...`) | Track B only: physical AT (`en`/`ar`), `200%`/`400%` zoom, physical Safari/WebKit, live Coolify HTTPS edge (**External**) |
| [`browser-production-v1-followups.md`](browser-production-v1-followups.md) | **Done (ready to archive)** | All local engineering & qualification slices (`V1`–`V7`, `Q01–Q16`, container `40/40`, `SECURITY.md`, `advisory-audit.yml`) delivered in Group 1 (`e19a4e5`..`6996800`) | External human/hardware/Coolify release gates consolidated into [`browser-launch-residual-gates.md`](browser-launch-residual-gates.md) |
| [`browser-interaction-performance-followups.md`](browser-interaction-performance-followups.md) | **Done (ready to archive)** | `EnableForHttps = true` (`H`), Playwright/CDP harness (`Q`), `36/36` core + `4/4` `1x` `QF01` in Group 1; `4x` `QF01` & `3/20` tail outliers closed in Group 2 (`2026-11-24`) | Closed locally; external hardware gates live in [`browser-launch-residual-gates.md`](browser-launch-residual-gates.md) |
| [`browser-ui-ux-redesign-followups.md`](browser-ui-ux-redesign-followups.md) | **Partial** | Slices J, T, R & most of E delivered in `4c6e247`, `851e0ec`, `ef50715`, `34707bf`, `1b2a210`, `43b2bf2`, `54132be`, `2a756ab` | `S18` custom contrast rejection, `S27` `textScale`/`motion`/layout prefs + Reset, `S04` short inline help (**Group 3**); live Wave 2/AT qualification (**External**) |
| [`terminal-hardening-follow-ups.md`](terminal-hardening-follow-ups.md) | **Partial** | Phase 5 (`80×24` workbench `e2a568b`), Vim/CUA, Phase 9A CI evidence, `ADR-terminal-editing-and-publication-lifetimes.md` | 64 MiB directory cap, real-PTY `eng/` harness, `_` mnemonics & strict AR parity tests, `--output-directory`/`--culture en\|ar`, `StringInfo` grapheme deletion, `Slots` benchmark/cache (**Group 3**); RTL/SSH/AT (**External**) |
| [`cli-discovery-adoption.md`](cli-discovery-adoption.md) | **Done (local Linux; cross-OS open)** | Canonical `0.0.1` CLI cutover (removed `env`/`catalogue show`/`artifact open\|format\|export\|preview`/`definition schema`), `--version`, `info`, `schema list\|export`, `definition describe\|diff\|test`, `doctor --require`, `bundle-create --draft`, numeric parser coordinates, `S14–S24` installed adoption (`2026-11-24`) | Cross-OS hosts (**External**) |
| [`cli-public-authoring-custody.md`](cli-public-authoring-custody.md) | **Partial** | Increment 1 (`dcc7617` `PublicDefinitionFiles.cs`, candidate `revise`) done | Increment 2 (`QF03`/`P23`): `Configurator.Artifacts/PublicDefinitions/` captured handles & kernel root lock (**Group 5**) |
| [`guided-configuration-delivery-event.md`](guided-configuration-delivery-event.md) | **Done (ready to archive post-commit)** | `DefinitionDelivery.cs` (`D1`), sibling `../Event/` v1->`0.0.1` rev `8` (`D2`), unified `familyId`, first-party local secrets, `10/10` `cmp`, `event-definition-human-labels.md` update, `ADR-configuration-experience-and-answer-authority.md` accepted, `configuration-experiences.md` journal (`D3`, `2026-11-24`) | External UX/AT/target-owner production trials (**External**) |
| [`universal-mvp-remaining-work.md`](universal-mvp-remaining-work.md) | **Partial (local Linux done)** | Native Linux x64, `NativeHost` 33/33, SDK `10.0.404`, §4 Grafana `13.2.2` Docker runtime proof & `store/grafana-oss/` promotion (`2026-11-24`) | §§1–3 Windows/macOS/ARM64 protected save & 4-RID matrix (**External**) |
| [`universal-configurator-followups.md`](universal-configurator-followups.md) | **Open (ADRs accepted)** | `.cfgvault` JWE profile vault (`encrypted-local-profiles`) shipped; `ADR-secret-store-integration-and-credential-sources.md` & `ADR-self-hosted-connected-browser-and-public-static-boundary.md` accepted | `SecretKit` Infisical pilot -> Azure Key Vault -> `Configurator.Browser.ConnectedHost` + Coolify/vault delta apply (**Group 4**); external testing & opt-in telemetry (**Trigger-gated**) |
| [`declarative-connectivity-probes.md`](declarative-connectivity-probes.md) | **Open (Direction locked 2026-11-27; unimplemented)** | Product direction & surface boundary locked (pure-.NET probes on CLI/TUI/Desktop; permanent exclusion on ISLAMU public & static Browser; optional/later on `ConnectedHost`) | Formal ADR + I-VSD intake -> Core metadata admission -> pure-.NET `Configurator.Probes` (`tcp-tls`, `grpc-check`, `http-discovery`, `smtp-handshake`) -> CLI/Desktop/Terminal -> optional later `ConnectedHost` (**Group 4**) |
| [`cross-platform-quality-required-followups.md`](cross-platform-quality-required-followups.md) | **Partial** | `QF07` done (`79382aa`); `QF01` closed (`2026-11-24`); `QF03`/`04`/`05`/`06`/`10` partial | `QF02`/`06`/`10` (**External**); `QF04` (**Group 3 / External**); `QF03` (**Group 5**); `QF05`/`08`/`09`/`11` (**External**) |
| [`cross-platform-feature-completeness-roadmap.md`](cross-platform-feature-completeness-roadmap.md) | **Superseded as executor** | `P01`–`P08`, `P14A`/`B`, `P15B`, `P16`–`P18`, `P19`/`46`/`49`, `P26`, `P27`, `P31`, `P38` undo, `P42` done | Remaining capabilities split into **Group 4** (`P09`–`13`/`P32`–`41`/`P43`/`44`), **Group 5** (`P23`), and **External** (`P20`–`22`/`45.5`/`47`/`48`/`50`) |
| [`desktop-installable-packages.md`](desktop-installable-packages.md) | **Partial** | Local-dev Arch `.pkg.tar.zst` (`e2ef3fb`) done | Phase 4 Linux `.deb`/`.rpm`/AppImage/`NOASSERTION`/AUR `*-bin` (**Group 5**); Phase 5 Win NSIS & Mac DMG/notarization (**External**) |
| [`desktop-governed-release-downloads.md`](desktop-governed-release-downloads.md) | **Open** | Detached provenance/qualification tools exist (`ff716dd`, `d63e879`) | Dry-run `ReleaseDesktopAssets.cs`, inert policy tests, CI Xvfb `NativeHost` (**Group 5**); live signing/upload (**External**) |
| [`desktop-platform-qualification.md`](desktop-platform-qualification.md) | **Blocked (Linux done)** | Linux x64 Avalonia & `NativeHost` 33/33 EN/AR (`1466db7`, `fc15603`) | Windows NTFS & macOS APFS protected writers, cross-OS `NativeHost`, 4-RID `Configurator.Release.proj` (**External**) |
| [`configurator-native-host-evidence.md`](configurator-native-host-evidence.md) | **Blocked** | Keyring-only adapters (`01178cf`); `.UseManagedSystemDialogs()` (`f060a21`) | Windows 10/11 & macOS Intel/ARM64 protected-save & second-principal verification (**External**) |
| [`definition-profile-target-adoption-trials.md`](definition-profile-target-adoption-trials.md) | **Open / Blocked** | Synthetic conformance + Grafana `13.2.2` Docker proof (`2026-11-24`) | Target-owner parser acceptance, physical AT (`en`/`ar`), scholarly I-VSD & usability trials (**External / Trigger-gated**) |
| [`configuration-format-expansion.md`](configuration-format-expansion.md) | **Trigger-gated** | Core handles `dotenv`/`json`/`yaml`/`markdown` (`DefinitionArtifactVocabulary.cs`) | TOML, INI, richer target schemas, lossless existing-file edit (**Trigger-gated**) |
| Config-file software and schema assets | **Trigger-gated (future direction; decided 2026-11-14)** | Research report and product direction recorded privately (`2026-12-03`); command execution permanently dropped; nothing implemented | Starts after the first official release plus one external adopter: three-layer schema split, TOML/KDL renderers, owned include file, preview vocabulary, MCP/agent surface, argument lists as text; 10 open product-owner decisions (**Trigger-gated**) |
| [`definition-profile-advanced-assertions.md`](definition-profile-advanced-assertions.md) | **Trigger-gated** | Bounded v2 `$ref` & `oneOf` live | `anyOf`/`allOf`/`not`/regex/`prefixItems`/recursive/remote `$ref` (**Trigger-gated**) |
| [`definition-profile-version-ranges.md`](definition-profile-version-ranges.md) | **Trigger-gated** | Exact `Ordinal` matching in `DefinitionRegistry.cs` | Bounded compatible version ranges (**Trigger-gated**) |
| [`maintainer-authoring-extensions.md`](maintainer-authoring-extensions.md) | **Trigger-gated** | Strict YAML, local `$defs`, transformation accounting live | Non-JSON YAML scalars, wider JSON Schema keywords, remote authoring `$ref` (**Trigger-gated**) |
| [`publisher-definition-distribution.md`](publisher-definition-distribution.md) | **Trigger-gated** | Bundled Store + SSRF-safe single-URL `/open` + `DefinitionDelivery.cs` | Hosted publisher indexes, provenance trust roots, digest-pinned fetch & cache (**Trigger-gated**) |
| [`separate-definition-store-repository.md`](separate-definition-store-repository.md) | **Trigger-gated (CI bug fixed in G1)** | `DefinitionStoreSourceRoot` override + `BuildDefinitionStore.cs` (`6c0b259`) ready | Split `store/` into standalone repo if governance volume demands (**Trigger-gated**; CI schema filename bug fixed in **Group 1**) |
| [`configuration-secret-generation.md`](configuration-secret-generation.md) | **Mostly Done** | Core/CLI/UI generation live (`df421ab`..`67251f2`); Event rev `8` opted `20` first-party secrets into `"local"` while locking `13` third-party issuer secrets to `"existing"` (`2026-11-24`) | Optional wordlist `Passphrase`/certs, quick-regenerate confirmation (**Trigger-gated**) |
| [`event-definition-human-labels.md`](event-definition-human-labels.md) | **Done (ongoing workflow)** | Event rev `8` (`0` `G12` bilingual advisories, `2026-11-24`); doc rewritten from retired exporter to handwritten YAML ownership | Ongoing future-revision maintainer guide only |
| [`core-directory-source-boundary.md`](core-directory-source-boundary.md) | **Done** | Core directory I/O moved to `Configurator.Artifacts/Composition/` (`79382aa`) | Non-Linux host proof covered by cross-OS matrix; ready to archive |
| [`release-fragment-restricted-markers.md`](release-fragment-restricted-markers.md) | **Done** | Fixed in `ReleaseInputPolicy.cs` (`96fc5f0`), fragments preserved | Re-confirm `ReleaseInputPolicyTests` when convenient; ready to archive |

### Open Residual Items in Recent Assessment Reports (`dev/report/`)
- [`configuration-experience-plan-coverage-gaps-2026-11-15.md`](../report/configuration-experience-plan-coverage-gaps-2026-11-15.md): `G01`, `G04`, `G06`–`G10` landed in Waves 1–2 (`4c6e247`..`623bbca`) and `G12` closed in Group 2 (`2026-11-24`); open residuals live in **Group 3** (`G02` `HasNewlyRelevantSettings`/nav span count, `G03` `AvailableOptionalCount`/`HiddenOptionalTitles`, `G05` `DESIGN.md:136` stale combobox text, `G11` Terminal Configure scrollable field list), plus Wave 2 live Chromium/zoom/AT gates (**External**).
- [`islamu-configurator-event-parity-and-ui-improvements-2026-11-16.md`](../report/islamu-configurator-event-parity-and-ui-improvements-2026-11-16.md): Items 1–6 & all §7 live bugs landed in Wave 2 (`1b2a210`..`2a756ab`); remaining row #7 (`ConfigurationNavigation.razor` badge noise) is scheduled in **Group 3**.

---

## Explicitly Blocked or Trigger-Gated Boundaries

1. **Non-Linux Protected Save & Multi-RID Hardware Gate:** No Windows 10/11 NTFS, macOS Intel/ARM64 APFS, or Linux ARM64 physical hosts with second unprivileged principals or OS code-signing/notarization custody exist in this environment (`STATUS.md:29-32,117-140`). Local Linux builds/unit checks must never claim cross-OS protected saving or signed publication.
2. **Human Accessibility, Zoom & Arabic Typography Gate:** Physical screen-reader/braille evaluation (`en`/`ar`), manual `200%`/`400%` reflow checks, Terminal Arabic SSH/tmux shaping, Safari/Firefox/mobile browsers, and scholarly I-VSD target trials cannot be replaced by headless unit suites or Linux Chromium tests.

---

## Backlog Maintenance Rules

1. **Do not duplicate active plans here:** Once a cluster is promoted into `dev/active/<task-name>/`, link it under `Priority Queue` and manage execution strictly in that triad's `-plan.md` / `-context.md` / `-tasks.md`.
2. **Retire finished files cleanly:** Move completed workstreams to `dev/zarchive/` and mark resolved standalone backlog notes for archival rather than leaving stale task lists unmarked.
3. **Mind `.gitignore` on explicit commits:** `dev/backlog/` is gitignored at the directory level (`git add -f -- dev/backlog/README.md` only when explicitly committing tracked backlog updates; never stage `dev/active/*` scratchpads).
4. **Refresh at workstream exit:** Whenever an active plan completes and archives to `dev/zarchive/`, update this `README.md` status table and promote the next Group.
