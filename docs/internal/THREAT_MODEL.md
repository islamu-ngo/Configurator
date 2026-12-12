# Configurator threat model

> **Audience:** Contributors | Integrators | AI agents
> **Kind:** Proposal
> **Status:** Draft; documents current contracts and open verification gates
> **Owner:** Artifacts/Security
> **Last Verified:** 2026-12-10
> **Source Anchors:** `AGENTS.md`, `PROJECTS.md`, `docs/internal/PROTECTED_ARTIFACTS.md`, `docs/internal/PRESENTATION_STATE.md`, `docs/internal/LAUNCH_CONTRACT.md`, `docs/internal/PACKAGING.md`, `islamic-value-sensitive-design/workstreams/i-vsd-configurator-architecture-quality-remediation.md`
> **Review basis:** Checkout documentation and recorded evidence; no new runtime qualification

## Scope and assets

Configurator turns bounded, data-only definitions and private local inputs into
candidate artifacts. This model covers the CLI, Terminal, Desktop, and static
Browser, including its optional static Host, and follows their build and release
inputs. It identifies loss of confidentiality, integrity, availability, and
accountability. It is not a test result, support matrix, or release approval.

- **Public data whose integrity matters:** authoring sources, canonical
  definitions, family/revision/digest bindings, launch selectors, catalogs,
  generated schemas, and published app and worker assets.
- **Restricted material:** answers, secret inputs and generated originals,
  imports, editor scratch text and private coordinates, undo state, prepared
  bytes, and local paths. An ordinary-looking field or draft does not make an
  answer-derived artifact public.
- **Authority and outcome facts:** accepted snapshots, consent and operation
  generations, selected local destinations, and receipts for actual delivery.
  Their integrity matters even when the facts contain no values.
- **Recovery and distribution material:** encrypted profile revisions,
  passphrases, keyring leases, recovery references, dependency and notice
  records, exact package bytes, detached evidence, and signing credentials.
  These have distinct owners and are not interchangeable forms of trust.

## Trust boundaries and actors

| Crossing | Accountable owner and limit |
|---|---|
| Publisher, catalog, local file, or launch pointer → admission | The publisher supplies public data, not code or credentials. Core alone owns bounded semantic admission and evaluation; native Artifacts acquires eligible filesystem inputs, and Browser owns public retrieval. A digest identifies admitted bytes, not a publisher. A pinned workspace does not silently follow catalog updates. |
| Operator controls or automation → accepted answers | The operator selects sources and actions; the user grants per-workspace Browser secret consent. Presentation owns the accepted state and operation authority for interactive clients; adapters own controls and resource lifetimes. The CLI calls Core and Artifacts directly and owns command dispatch and result delivery. A definition cannot grant consent, local file authority, or permission to apply its output. |
| Local preparation → OS, clipboard, or downloaded file | Native Artifacts owns protected installation and its receipts; CLI, Terminal, and Desktop select destinations and report outcomes. Browser owns deliberate reveal, copy, and download; the receiving OS, browser, or tool owns what happens afterward. Browser exports do not prove native protection or completed delivery. |
| Public static origin → local Browser runtime | The origin and static Host distribute code and public assets, not an answer workspace. The operator must trust the served code and local browser environment. The static Browser has **no telemetry or answer-bearing network requests**. A public definition fetch before answer entry is not a target connection. |
| Prepared artifact → target application | The target owner separately authenticates, validates, authorizes, and applies. No launch route, definition label, successful export, or local save gives Configurator **remote target authority**, including authentication, administration, or apply. A separately packaged connected host is planned and outside this model. |
| Contributor/build inputs → payload/evidence → downstream recipient | Engineering owns checked inputs and evidence retention; the authorized Configurator release steward alone governs signing and distribution approval. Static hosting, local package creation, and verification confer **no publishing authorization**. Downstream recipients must obtain trusted expected identities independently. |

Threat actors include misleading source publishers and links, a local process
with access to a selected directory or shared device, stale callbacks or
competing operations acting with out-of-date authority, and compromised
dependencies, build inputs, or distribution infrastructure. Trusted operators
can also mistake a draft for complete output, or a failed save for proof that
nothing was installed. Configurator is not a sandbox against a compromised
origin, browser extension, privileged local process, or OS.

## STRIDE by data path

S = spoofing; T = tampering; R = repudiation (disputed action or outcome);
I = information disclosure; D = denial of service; E = elevation of privilege.
The controls below are contract boundaries; their presence here does not certify
implementation, host behavior, or resistance to every threat.

| Path | Threat and required control | Finding |
|---|---|---|
| Public definition, Store, and Browser launch → Core | **S/T/E:** A misleading source or reused revision can impersonate an admitted definition or present authored text as authority. Admit data through the closed grammar; check canonical identity, selectors and any expected digest before answers. Do not equate admission with trust or editing completeness. **I/D:** Public retrieval is bounded, credential-free HTTPS before custody; active work blocks source retrieval. Local and remote parsing enforce limits and reject with value-safe diagnostics. | IVSD-F001, IVSD-F002, IVSD-F003 |
| Local definition/project acquisition and private import → Core/Presentation | **T/E:** A changed source or incompatible input must not switch the accepted workspace or grant new I/O. Native directory/closure capture is descriptor-bound and rechecks the expected source before handoff; it is not an atomic filesystem snapshot. Browser gates raw answer import on current custody and consent, even for apparently public definitions. **I/D:** Keep bytes and dynamic coordinates private, bound the read and parsing work, and do not silently adopt a partial or stale proposal. | IVSD-F001, IVSD-F002, IVSD-F003, IVSD-F005 |
| Edits, document Apply, transfer, secret operations, and preparation | **S/T/E:** A reused path, row token or dialog is not authority for a new workspace. Adopt only under current owner, revision, generation and consent; preserve explicit absence and reject ineligible changes. **I/R:** Share sensitivity and typed, value-safe correction facts; distinguish draft from complete, and cancellation or fault from invalid input. **D:** Bound work so correction and cancellation remain reachable; measure that on the actual clients. | IVSD-F001, IVSD-F002, IVSD-F003, IVSD-F004, IVSD-F008 |
| Browser workspace → public cache, interop, or deliberate export | **I/E:** Public caches, URLs, requests and service-worker messages must exclude private material. Interop handles authorize only the captured local exposure; retirement prevents subsequent stale exposure, not recall of prior copies. **S/T/D:** Keep public asset inventory, cache readiness, and static serving policy constrained; verify framing, asset responses, and updates using the published Host and Browser, not just component markup. **R:** Record a download request as a request, not verified installation. | IVSD-F002, IVSD-F003, IVSD-F004, IVSD-F006 |
| Native preparation → local installation and receipts | **T/E:** Artifacts must refuse unsafe destinations, conflicts and unsupported hosts; never overwrite or substitute an ordinary writer. **I:** Keep answer-derived output restricted; destination hints are not file authority. **R/D:** Preserve per-file installation, immediate verification, cleanup, and cancellation facts separately. A stopped bundle can leave an installed prefix; no automatic rollback or false no-write claim. | IVSD-F004, IVSD-F005, IVSD-F006 |
| Profile file → reopen, recovery, or reseal | **S/T/E:** A listing, filename, recipient label, or previous successful open does not authenticate the selected snapshot. Bind recovery to the exact selected bytes, authenticated identities and independently retained reference; do not silently change recipients or unlock methods. **I/D:** Keep leases and passphrases bounded and local; treat lost credentials and old revisions as distinct recovery risks. | IVSD-F002, IVSD-F005, IVSD-F006 |
| Build, package, and detached evidence → distribution | **S/T/E:** Pin and review dependencies and tools, verify actual consumed inputs and package closure, and do not turn an unsigned receipt or inherited signer into authority. **I:** Exclude raw logs, credentials and physical paths from distributable evidence. **R/D:** Bind retained evidence to exact bytes, preserve failures and missing evidence, and verify retrieval from the retained copy. Evidence expiry or loss cannot be treated as a pass. | IVSD-F006, IVSD-F007, IVSD-F008 |

## Late completion and replay

Separate **which answers were used**, **whether the result can become
current**, and **whether physical work has settled**. A result can match a
visible coordinate and still belong to an old form, row, consent epoch, or
operation. The owning adapter checks captured authority at adoption or
exposure, not just when starting. Revision and operation generation are
different checks; a view-only change need not create a new answer revision.

- An edit, replacement, cancellation, consent revocation or disposal retires
  the applicable authority. Reconsenting or reopening the same coordinate
  does not revive an old read, generation result, document candidate, export
  handle, navigation confirmation, or callback. Private output is retired
  before awaiting cleanup; late owners clean up what they captured, not a
  replacement workspace's resources.
- Cancellation does not establish physical settlement. A native operation may
  finish cleanup or have installed a file after UI eligibility ended. Preserve
  known installation (including installed-but-unverified) separately from the
  stale workspace result; unresolved outcomes stay unknown. A retry is a new
  authorized attempt, not a replay of a consumed preparation.
- An old profile revision or qualification receipt can be valid for its own
  identity but wrong for today's selection. Compare to the independently
  expected snapshot or payload, not an identity supplied solely by the
  candidate. A matching digest does not establish freshness or authenticity
  without a trusted binding.

See [Presentation state](PRESENTATION_STATE.md), [protected native
artifacts](PROTECTED_ARTIFACTS.md), and the [Browser launch and custody
contract](LAUNCH_CONTRACT.md).

## Retention and supply-chain limits

Ordinary Browser answers, imports, and preparation are transient and stay in
the local editor. Persist only allowlisted non-private preferences and admitted
public cache data. The [dedicated portable-profile
worker](BROWSER_UI.md#portable-profile-integration) is a separate, local custody
boundary for explicit profile operations, not a service worker, network path,
or a way to offload ordinary editing. A deliberately saved encrypted profile
remains private; a stripped comparison file is not a restore input. Native
profile revisions and sidecars may persist; changing access to a new revision
does not revoke old copies or their recipients. Restrict owned buffers and
clear them at their owning boundary, but do not claim physical erasure of
runtime copies, immutable strings, clipboard contents, downloads, password
manager data, or backups. The browser's own update traffic is not an
application telemetry channel or proof of physical network silence.

Use synthetic inputs for verification. Keep raw logs, TRX/coverage, physical
capture paths and environment details in private custody; safe retained
reports should carry logical identities, counts and outcomes, not answers.
Diagnostics are not an audit trail of user input. An independently retained
expected digest and detached, value-safe evidence can bind source and build
recipe to package bytes and observed scenarios. They do not authenticate the
producer, prove complete input capture, or imply permission to publish.
Review the resolved and shipped dependency closure (including SDK/workload,
container and Browser/worker assets), keep original notices and component
terms, and distinguish build-only tools from runtime dependencies. A passed
packaging check, SBOM, or symbol/source mapping does not establish signer
authority. Signed publication stays fail-closed pending Configurator-specific
custody, promotion, revocation and distribution approval; no Event keys or
trust transfer. See [Packaging](PACKAGING.md), [Testing](TESTING.md), and the
[Release Runbook](RELEASE_RUNBOOK.md).

## Verification ownership and open findings

The [current I-VSD assessment](../../islamic-value-sensitive-design/workstreams/i-vsd-configurator-architecture-quality-remediation.md#findings)
owns finding lifecycle and mitigation IDs; the
[architecture remediation follow-up](../../dev/backlog/README.md#architecture-remediation-follow-up)
records the archived execution ledger and outstanding evidence. All eight pairs are open in the
assessment. The checks below describe the evidence needed; listing them does
not mark them passed or waive any gate.

| Stable finding → mitigation | Owner and verification |
|---|---|
| IVSD-F001 → IVSD-M001: truthful admission and complete editing | Core, Presentation and client owners: `TASK-2.3`, `TASK-2.4` and Phase 3. Use independent root-map and root-variant vectors and cross-client correction/import/preparation journeys. Verify absence and unowned-entry handling; leave unsupported shapes explicit. |
| IVSD-F002 → IVSD-M002: consent, custody and static exposure | Browser, Presentation and Host: `TASK-1.1`, `TASK-1.2`, `TASK-1.7`, with `TASK-1.6` for late results. Hold synthetic operations across revocation, replacement and disposal; verify retirement, deferred readiness and value-safe sinks. Observe requests, caches and headers on the exact published surface. |
| IVSD-F003 → IVSD-M003: reachable correction and cancellation | Presentation and client owners: `TASK-2.6` and Phase 5, plus exact-payload interaction measurements. Retain first-use and outlier results; preserve feedback budgets below 50 ms at 1x and 200 ms at 4x and any stricter journey limits. Keyboard, RTL, device and assistive-technology evidence remain separate. |
| IVSD-F004 → IVSD-M004: truthful, private failure delivery | Terminal, CLI and Presentation: `TASK-1.5` and `TASK-1.7`. Exercise invalid input, cancellation, faults and partial save; inspect value-safe diagnostics and the CLI's actual routes through one final envelope. |
| IVSD-F005 → IVSD-M005: bounded native authority | Core, Artifacts and native clients: `TASK-1.3` concurrency/refusal and the `TASK-2.5` Browser closure check. Keep descriptor capture/recheck and per-file settlement tests at the native owner. Verify conflicts, unsupported-host refusal without an artifact, and protection on the claimed host/filesystem. |
| IVSD-F006 → IVSD-M006: support claims narrower than evidence | Release/support, client and accessibility owners: `TASK-6.1` and `TASK-6.2` for wording and parity. Separately bind qualification to client, payload, package and executing host, capability, locale and scenario. Require real Browser, native/installed-package, device, AT and participant evidence for corresponding claims. |
| IVSD-F007 → IVSD-M007: durable evidence and independent signing | Release engineering and authorized steward: `TASK-0.8`, `TASK-6.4`, `TASK-6.5` for local checks and package metadata. Verify exact-binding rejection, copied evidence retrieval and retained dependency terms. Separately require custody, promotion, revocation and release approval before activation. |
| IVSD-F008 → IVSD-M008: coherent lifetimes and shared semantics | Presentation, client and AgentWorkflow owners: Phases 2, 4 and 5, with `TASK-1.6` for stale-result assurance. Exercise independent conformance, semantic-intent negatives and a representative cross-client maintenance change; do not substitute a size or style check for an invariant test. |

**Measured is not qualified.** The remediation baseline records dynamic
Core and Presentation coverage from specific local runs; it does not measure
mutation coverage or qualify client security. Coverage for other owners is
unmeasured in that baseline. The broader solution run did not finish and
included failures; it is not a clean pass. Scoped prior Browser AOT profile
observations at root and a configured subpath are documented under
[worker publication](PACKAGING.md#independent-profile-worker-publication).
They do not prove current-payload custody in every engine, physical worker
termination, peak memory, or accessibility. Prior native/X11 execution,
compilation for a RID, and tested refusal are distinct from protected-save
support for an installed package. Follow the [support index](STATUS.md) and
[operations records](OPERATIONS.md) for the corresponding evidence.

Actual-host, assistive-technology and participant qualification, and
independently authorized trust remain separate gates. Missing, failed,
unexecuted and verified-unsupported results must remain distinguishable.
Revisit this model if a change introduces a private sink, new transport,
different authority holder, or wider qualification claim; this draft accepts
no such change and does not close any finding.
