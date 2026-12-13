# Status And Evidence Index

> **Audience:** Contributors | Integrators | AI agents
> **Status:** Mixed; current implementation routes and bounded historical evidence
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-13
> **Source Anchors:** `docs/internal/CLI_CONTRACT.md`, `docs/internal/IMPORT_COMPARISON.md`, `docs/internal/OPERATIONS.md`, `docs/internal/adr/`

This index separates claims that require different evidence. It routes to the
owning record without repeating test totals or creating a new acceptance gate.
The date above records the latest review. Dated observations below apply to
the builds and hosts that were checked.
Use the [knowledge map](KNOWLEDGE_MAP.md) for document lifecycle and the
[current procedure entry](OPERATIONS.md#current-procedure-entry) for execution.

## Layered clients and catalogue delivery (2026-12-13)

The [architecture decision](adr/ADR-layered-client-boundaries.md) records the
split between interactive state, batch preparation and catalogue resources.
Use [local package observations](OPERATIONS.md#layered-client-verification-2026-12-13)
for the Linux and browser results. The refreshed Desktop package passed
the Linux dark-theme checks. Browser functionality passed across three
engines. Three timing runs of the same package missed different budgets.
The most recent met 44/56 interaction and 7/8 preparation limits. Performance, independent
Worker provenance, human accessibility review and other operating systems
remain unqualified.

## Ecosystem dogfooding, canonical CLI, Grafana proof & Browser 4x Track A (2026-11-24)

The Event revision and numbered Store snapshot paths in this historical section
were superseded by the software-version Store migration described below.

Phases 1–6 of `ecosystem-dogfooding-cli-and-perf` (verified locally on `2026-11-24`; git commits pending explicit authorization) delivered:

- **Browser `4x` Track A Closure:** Single-pass cooperative `DefinitionPreparationSession`, `ZeroingByteBufferWriter`, admission-time precomputed `DefinitionNode.{RequiredSet,HasOptionalDescendant}`, and two-phase `ConfigurationReview` effects hydration closed all Track A `4x` latency breaches on rebuilt hardened container `sha256:6f56bbed3df0006fb0183567e4669c29fb968b89112cd2f7ea1d9db6305a5a53` (`payloadDigest` `59eb19ae44c0f85a92bf5be3dc9f3596a218c0f2e5871e08e6908aa10272c91f`): `MeasureInteractiveWork.cs` exited `0` (`56/56` cohorts) and `QF01` passed `8/8` (`passed: true`; see [Browser v1 qualification Section 7](releases/browser-v1-qualification.md#7-track-a-4x-performance-tail-closure-addendum-2026-11-24)).
- **Core Authoring Engines & Canonical `0.0.1` CLI:** Value-safe numeric parser coordinates (`CompositionSourceLocation` / `DefinitionAuthoringDiagnostic`), expanded `G12` conditional/choice linting (`DefinitionQualityLinter`), semantic `DefinitionRevisionComparison`, and bounded data-only `DefinitionFixtureRunner` (`schemas/configurator-fixtures.schema.json`); breaking removal of deprecated CLI routes (`env`, `catalogue show`, `artifact open|format|export|preview`, `definition schema`) without shims; addition of `--version`, `info`, `schema list|export`, paged/digest-fenced `definition describe`, `definition diff`, `definition test`, `doctor --require`, and explicit `artifact bundle-create --draft`, with regenerated CLI schema, reference, ratchets, updated portable `skills/configurator-integrate/`, and outside-checkout `CliInstalledAdoptionTests`.
- **Generic Unsigned Delivery & Auditable Store Conformance:** Added `eng/configurator/DefinitionDelivery.cs` (`trustBoundary: "unsigned-local-verification-only"`, SSRF-fenced public HTTPS validation) and bounded Store `conformance` evidence (`format-only`, `fixture-verified`, `target-runtime-verified`) in `BuildDefinitionStore.cs`, Presentation, and Browser Store detail pages without implying signatures or target apply authority.
- **Target Dogfooding (Event `0.0.1` Rev `8` & Grafana OSS `13.2.2`):** Advanced `islamu-event` to rev `8` (`0` `G12` bilingual advisories, `20` first-party local CSPRNG secrets / `13` third-party `existing`, unified family `f79259e8-af23-49b0-8d8d-6e371cc96080`, immutable `store/islamu-event/releases/1..7.json` + `8.json`, 3-way & `10/10` cross-repo `cmp` parity against migrated sibling `../Event` with zero Event build dependency). Verified `examples/grafana-13.2.2` transiently against pinned `grafana/grafana@sha256:ac461fb352abc50da10a51c7d02462e9c05488f11f53f14b3ad79a8145f638a0` (`/api/health` HTTP `200`, verified `.env` + Graphite provisioning) and promoted logo-free MIT `store/grafana-oss/` (`3` bundled Store projects; see [Operations](OPERATIONS.md#track-a-performance-closure-canonical-cli-event-rev-8--grafana-1322-docker-proof-2026-11-24)).
- **Accepted Architecture Decision:** [Configuration experience and answer authority](adr/ADR-configuration-experience-and-answer-authority.md) promoted to `Accepted`; durable findings recorded in [`dev/_journal/domains/configuration-experiences.md`](../../dev/_journal/domains/configuration-experiences.md).

**Remaining open gates (unchanged boundaries):** Browser Track B external human/hardware gates (physical screen-reader/braille `en`/`ar`, manual `200%`/`400%` browser zoom, physical macOS/iOS Safari, live Coolify HTTPS edge), non-Linux protected-save writers (`win-x64`, `osx-arm64`), independent cryptographic signing authority, and quarantined release-engineering baseline (`TrustedVerifierPackagingTests` / `ReleaseCandidateVerificationTests`).

## Static environment-schema interoperability closeout (2026-12-04)

Implemented bounded static environment-schema import, reviewed CLI scaffolding,
declared native project compilation, and transient local preparation across CLI,
Desktop, Terminal and Browser. Preparation semantics use `PreparationDefinition`;
registry admission, retained profiles and publication still require a distributable
`Definition`. See the [CLI contract](CLI_CONTRACT.md),
[preparation ownership](PRESENTATION_STATE.md) and
[native source capture](PROTECTED_ARTIFACTS.md).

The Store now selects exact software versions and keeps one source per distinct
schema, including one editable unreleased Event `v0.1` source. Released payloads
remain digest-pinned. Project delivery receipts bind declared source files
independently from canonical runtime identity. See the
[Store contract](DEFINITION_STORE.md) and [public guide](../public/definition-store.md).

The completed [execution ledger](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-tasks.md)
and [evidence record](../../dev/zarchive/env-schema-interoperability/env-schema-interoperability-context.md)
are archived. Recorded verification includes affected owner suites, native schema
and ratchet checks, Linux native workflows, Chromium custody checks and a
solution-wide Release build. These are revision-specific results, not a fresh
qualification of every later change. OS chooser navigation, independent assistive
technology, cross-engine qualification, hosted delivery, production signing and
target startup remain outside those results. No release or outreach is implied.

## Desktop SukiUI development verification (2026-11-29)

The development build uses SukiUI appearance and a fixed stage rail over the
existing workspace. The Desktop Release suite passed 500/500 tests and the
full 33-check X11 suite passed in both English and Arabic.
A private Linux x64 bundle opened on X11. See the [Desktop qualification
record](DESKTOP_CLIENT.md#sukiui-development-verification-2026-11-29) for the
scope of the native, package, and Architecture evidence. This is not a release
or an accessibility certification.

## Browser static launch readiness & qualification (2026-11-23)

Phases 1–6 of `browser-launch-readiness` completed static Host hardening (`/settings`, `/settings/{section}`, `/explore/{id}`, `GET`/`HEAD /healthz`, genuine HTTPS Brotli/Gzip `EnableForHttps = true` with `Vary: Accept-Encoding`, curl-free loopback-fenced `--healthcheck`, repaired `Dockerfile.dockerignore` with zero-Docker & zero-SecretKit `StandaloneArchitectureTests` guards, and unversioned Store CI schema alignment), retryable offline service-worker initialization + clean-entry partial cache-eviction recovery + WCAG 2.2 AA `/open` selective retained deletion & atomic `32 MiB` `BrowserDefinitionRegistry` byte ceiling, all-5-shape schema-safe nested `answer-conflict` locations from Core through shared Presentation `ImportAutofillSchema`/`ExplainImportSchema` into Browser Compare & Autofill alongside `en`/`ar` hosted-code/extension custody disclosure beside `#secret-consent` and `/help#custody`, weekly full-repo NuGet/license/Action-pin auditing (`.github/workflows/advisory-audit.yml`), Steward-confirmed `SECURITY.md` disclosure terms + Browser Host CSP scope restoration + Coolify exact-digest rollback runbooks, and the unified `eng/configurator/Configurator.BrowserQualification` (`Microsoft.Playwright` `1.65.1`, MIT, outside `src/`) runner.

The [static Browser v1 qualification record](releases/browser-v1-qualification.md) and [closure entry](OPERATIONS.md#browser-static-launch-security-ops--qualification-closure-2026-11-23) bind exact container image `sha256:9eb64f06533d3059fab2053b46e92be19ce9ddc42dc98fb7521171a6af3c07d9` (`UID 1654`, hardened read-only, `HEALTHCHECK` healthy & fail-closed stopped), `service-worker-assets.js` `c4e582ccb06faa77602dee527adb06d8d6f841389c0f89971a4397e7caef0288`, containerized `BrowserHostPolicyTests` (`40/40`), `BrowserStorePackageTests` (`2/2`), `StandalonePackageTests/BrowserPackage*` (`1/1`), `ProfileWorkerHostTests.mjs` (`12/12`), live `Q01–Q16` passing **`32/32`** across **Chromium (`16/16`)** and **Firefox (`16/16`)** with `ValidateSupportQualification.cs` exit `0`, and **`36/36`** mandatory core Chromium CDP cohorts + **`4/4`** `1x` `QF01` near-limit preparations passing.

**Explicit open gates (not closed by local Linux execution):**
- **`4x` throttled near-limit preparation (`QF01`) & 3 extended-scale tail breaches:** Under `4x` CPU throttling, `wide-nested-object` (`214.1ms`) and `large-map-list` (`224.4ms`) exceeded the `200ms` `QF01` prep budget, `few-root-deep-tree` reverse hit `p95=407.1ms` (`> 400ms`), and `compact-600` logged single first-use (`50.5ms` at `1x`) and GC (`214.2ms` at `4x`) feedback outliers — retained honestly for bounded `DefinitionPreparationSession` / tail optimization.
- **WebKit / Safari on macOS & iOS hardware:** Playwright WebKit failed launch on the Arch Linux host (`libicu74`/`libxml2` absent); real Apple WebKit hardware verification remains open.
- **Physical screen-reader/braille (`en`/`ar`), manual `200%`/`400%` zoom, and live Coolify HTTPS edge deployment/rollback drill:** Remain human/external release gates (receipt keeps `assistive-technology` explicitly `unexecuted`).

## Configuration experience qualification (2026-11-16)

All four clients and Core/CLI share unified configuration-experience contracts:
windowed Browser semantic workspace (`<= 1,400` active DOM nodes, zero-match
recovery, `ErrorSummary`, `F7`/`F8`/`F9`, progressive `/open`/`Catalogue`/`Explore`/Vault
disclosure), Avalonia Desktop responsive `SplitView` with bounded `VirtualizingStackPanel`
and `Ctrl+Shift+E` document drawer, Terminal `80×24` Master-Detail workbench with
`5`-shortcut `StatusBar` and focus-fenced Vim/CUA navigation, four structural quality
lint rules with `definition lint --strict`, and Event `revision 7` passing at zero
lint warnings (`diagnosticsTotal: 0`). The [current execution record](OPERATIONS.md#unified-workbench-closure-terminal-pty-strict-linter--event-rev-7-2026-11-16-phases-78)
records the exact post-edit owner runs, fresh Linux x64 & Browser packages, live PTY
smokes (`en`/`ar` at `80×24` and `120×36`), and Desktop `en`/`ar` X11 runs (`33/33`).

Physical screen-reader/braille assistive-technology evaluation (`en` and `ar` steward
sign-off), containerized `BrowserHostPolicyTests` (`22` tests requiring `CONFIGURATOR_HOST_URL`),
and expanded non-Linux OS host qualification remain separate open gates and prevent
blanket AT or cross-OS claims.

## Configuration experience unification (2026-11-18)

Browser, Desktop, and Presentation share the unified ISLAMU Event 8-preset
(`ThemePresetCatalog`) and Custom `Natural + Brand` HSL theme engine across
**System**, **Light**, **Dark**, **Light High Contrast**, and **Dark High Contrast**;
top-level **Settings** with non-invalidating in-place **← Return to configuration**;
1-row Configure Ribbon over resizable Start (`240–460` default `310`) and
Tabbed End (`Inspector (F2)` | `Document (JSON)`, `300–620` default `360`,
`420`-unit center content floor) docks; deduplicated section-header review actions;
localized Desktop operation status display (`StatusDisplay`), EN/AR
`WireKeyCopiedStatus`, mnemonic-free `OptionalEditors`; and compact 2-per-row
landscape Store cards with fail-closed offline PNG logos (`iconDataUri` `<= 12 KiB`,
`CC-BY-4.0`) and `ⓘ` **Project details** modals. The [closure record](OPERATIONS.md#configuration-experience-unification-closure-2026-11-18-wave-2-phases-16)
records post-edit solution builds, generator/doc checks, fresh packages, unit
suites, and Desktop `en`/`ar` X11 native checks (`33/33`). Live Chromium browser
re-walkthrough on the regenerated Wave 2 WASM payload, containerized
`BrowserHostPolicyTests`, and physical assistive-technology review remain separate
open gates.

## Implemented scope

| Scope | Current owner and disposition | Evidence boundary |
| --- | --- | --- |
| Bounded definition 0.0.1, compilation and evaluation | [Conformance profile](DEFINITION_CONFORMANCE_PROFILE.md), [Core contract](CORE_DEFINITION_CONTRACT.md), [maintainer authoring](MAINTAINER_AUTHORING.md); one current development format | [Earlier qualification](OPERATIONS.md#definition-v2-qualification) and [final delivery](OPERATIONS.md#final-definition-delivery-and-responsibility) retain prior candidate evidence and do not qualify changed payloads |
| Shared workspace, Browser and native ownership | [Presentation](PRESENTATION_STATE.md), [Browser](BROWSER_UI.md), [Desktop](DESKTOP_CLIENT.md), [Terminal](TERMINAL_CLIENT.md) | [Cross-platform program qualification](OPERATIONS.md#cross-platform-quality-program-qualification-2026-10-27) retains delivered mechanisms and open duties |
| Ordinary configuration import and comparison | [Import/comparison](IMPORT_COMPARISON.md); implementation in progress, client/package qualification pending | [Accepted assessment design](adr/ADR-artifact-import-comparison.md) is not delivery or actual-client evidence |
| Machine CLI | [CLI contract](CLI_CONTRACT.md); current 0.0.1 machine format includes explicit local secret operations | Authoring/runtime, answers and command formats share the fixed development baseline; historical evidence does not qualify a changed payload |
| Schema-driven secret policies and operations | [Cryptography contract](SECRET_CRYPTOGRAPHY.md), [shared workspace](PRESENTATION_STATE.md), [synthetic example](../../examples/secret-generation/README.md) | Source and unit checks, published AOT execution, native clipboard checks and target acceptance require separate evidence; prior package observations do not qualify these additions |
| Encrypted local profiles and schema upgrades | [Cryptography](SECRET_CRYPTOGRAPHY.md), [schema planning](CORE_DEFINITION_CONTRACT.md#admitted-profile-schema-planning), [restricted store/keyrings](PROTECTED_ARTIFACTS.md#os-keyring-ownership), [decision](adr/ADR-encrypted-local-profiles-and-target-apply.md); Core, native adapters and all four client integrations implemented | [Packaging evidence and limits](PACKAGING.md#independent-profile-worker-publication) separates ordinary publication from injected keyring tests, unqualified hosts/AT and unresolved capture/provenance qualification |

## Package admission

[Packaging](PACKAGING.md) owns admitted surfaces, RIDs, package closure and
publication commands. [Definition v2 qualification](OPERATIONS.md#definition-v2-qualification)
and [cross-platform final packages](OPERATIONS.md#final-packages-and-actual-surfaces)
record actual local publications and their checks. Cross-publication, package
admission and execution on the target host are distinct. No prior package
result closes the secret-generation or machine 0.0.1 qualification. The
[current baseline record](OPERATIONS.md#fixed-development-baseline-001-2026-11-02)
provides separate solution, package, browser and Linux native evidence and records
the repair of the obsolete Artifacts fixtures. It does not extend those claims
to other hosts or target applications.

## Executed surface and host

| Surface | Implemented capability | Observed host/scenario | Identity and execution record | Limit |
| --- | --- | --- | --- | --- |
| Desktop | Native interactive configuration and publication | Linux x64 X11 native guards, including English/Arabic observations | [Definition-v2 qualification](OPERATIONS.md#definition-v2-qualification), [retained identity](OPERATIONS.md#qa-matrix-and-retained-identity) | Does not qualify Terminal, every picker, another host or assistive technology |
| Terminal | Keyboard configuration and native publication | Actual published process at its recorded terminal dimensions, synthetic protected output | [Definition-v2 Terminal record](OPERATIONS.md#definition-v2-qualification), [final delivery](OPERATIONS.md#final-definition-delivery-and-responsibility) | Desktop X11 guard totals do not describe this process; full bidirectional shaping and assistive technology remain separate |
| Browser | Static local workspace and deliberate export | Published AOT desktop/mobile layouts, offline, RTL and custody exercises | [Definition-v2 Browser record](OPERATIONS.md#definition-v2-qualification), [final packages](OPERATIONS.md#final-packages-and-actual-surfaces) | Browser exports do not establish native file protection; recorded package identity matters |
| CLI | Offline machine preparation and publication | Standalone Linux x64 complete/incomplete and create-only conflict scenarios | [Recorded CLI qualification](OPERATIONS.md#definition-v2-qualification), [final delivery](OPERATIONS.md#final-definition-delivery-and-responsibility) | Earlier command-version/package evidence does not qualify current contract |
| Browser performance | Revision-bound editing and rendering | Reference-host indexed-edit measurements | [Frozen candidate](OPERATIONS.md#frozen-indexed-edit-candidate-2026-10-23), [committed editor](OPERATIONS.md#committed-aot-editor-candidate-2026-10-24) | Candidate-specific, not a latency promise for later packages or devices |
| Additional native hosts/installers | See package-admission contract | Pending actual-host duties | [Host evidence follow-up](../../dev/backlog/configurator-native-host-evidence.md), [required duties](../../dev/backlog/cross-platform-quality-required-followups.md) | Cross-publication and Linux x64 passes are not execution on another host |

## Source/package identity and evidence availability

Source revisions, executable digests and Browser asset inventories identify
different things. Retain their relationships as recorded in
[native retained identity](OPERATIONS.md#qa-matrix-and-retained-identity),
[cross-platform final packages](OPERATIONS.md#final-packages-and-actual-surfaces)
and [v2 final delivery](OPERATIONS.md#final-definition-delivery-and-responsibility).
Do not substitute a source revision for an executed payload hash or relabel an
earlier cohort as the final package.

Tracked prose preserves the recorded observations and references. Paths under
`.tmp/`, `.omo/evidence/`, `TestResults/` and `artifacts/`, session handles and
temporary screenshots can refer to ignored, overwritten or unavailable local
material. Their present availability and original bytes were not inspected by
this documentation correction. A citation to that record is not independent
reproduction. Evidence reuse must distinguish the durable narrative, retained
identity and actually available underlying artifact; missing material stays an
explicit evidence limit rather than an inferred pass.

## Protected save

[Protected artifacts](PROTECTED_ARTIFACTS.md) owns create-only native publication,
installation/verification/cleanup facts and unsupported-host refusal.
[Native ownership qualification](OPERATIONS.md#native-ownership-qualification-2026-10-27)
and [v2 qualification](OPERATIONS.md#definition-v2-qualification) provide bounded
Linux evidence. Other hosts require their own
[host evidence](../../dev/backlog/configurator-native-host-evidence.md).
Deliberate Browser copy/download is not protected native save, and cancellation
does not retract an established installation.
Implemented Windows Credential Manager and macOS Keychain storage are separate
key-custody capabilities; protected Windows/macOS saving remains unsupported/planned pending
its own implementation and host evidence.

## Accessibility

[Committed AOT editor evidence](OPERATIONS.md#committed-aot-editor-candidate-2026-10-24)
records named focus, reflow, RTL and actual browser-zoom observations;
[final surfaces](OPERATIONS.md#final-packages-and-actual-surfaces) and
[v2 qualification](OPERATIONS.md#definition-v2-qualification) record later scoped
inspection. These are not whole-product WCAG certification, screen-reader speech,
complete translation review or stakeholder usability evidence.
[Required duties](../../dev/backlog/cross-platform-quality-required-followups.md)
and [independent adoption trials](../../dev/backlog/definition-profile-target-adoption-trials.md)
retain those gaps.

## Releases

[Release runbook](RELEASE_RUNBOOK.md) and [release tooling](../../eng/release/README.md)
own local validation, immutable inputs and independent publication authority.
Local package production and engineering checks do not establish signing,
promotion, deployment, remote CI success or a published release. Historical
release-input failures remain in their dated Operations records; this index
neither repairs nor reclassifies release inputs.

## Target acceptance

[Definition runtime boundary](adr/ADR-definition-runtime-boundary.md) and the
[Core contract](CORE_DEFINITION_CONTRACT.md) retain target-owned semantic
validation and authorization. Complete preparation, synthetic byte equality,
Event reference projections and a completed comparison cannot establish that
an application accepted the result. [Independent target trials](../../dev/backlog/definition-profile-target-adoption-trials.md)
and [Event delivery](../../dev/backlog/guided-configuration-delivery-event.md)
remain separate evidence owners. No target apply/admin authority follows from
this index or any package pass.
