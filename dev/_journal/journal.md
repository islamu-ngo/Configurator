# Dev Journal

Last Updated: 2026-12-13 Europe/Brussels

## Index & Recent

Use [README.md](README.md), [FINDING_TEMPLATE.md](FINDING_TEMPLATE.md) and [PROMOTION_RULES.md](PROMOTION_RULES.md) for recording and promotion. This is Configurator-owned evidence; Event findings are not copied as Configurator history.

## Durable Findings

Append observed target findings chronologically using the template.

- 2026-11-12 - [Authored order, nested activation and value-keyed choice keys](domains/definition-authoring.md).
- 2026-11-12 - [Nesting exposes per-top-level-member assumptions](domains/definition-authoring.md).

- 2026-10-30 - [Comparison normalization stalls and retention instrumentation](domains/artifact-import-comparison.md).

- 2026-10-10 — [Inherited privacy, expansion budgets, schema reference scope, lineage and published closure](domains/definition-authoring.md).

- 2026-10-09 — [Browser cache capabilities and download filename custody](domains/presentation-and-clients.md).

[2026-10-09 Europe/Brussels] — Deferred text events can invalidate imported Desktop state

**Context**: During Desktop functional-readiness implementation, the isolated native X11 harness exercised supported inverse import through the actual controls after the headless baseline passed.

**Symptom / Observation**: Import initially reported `import-ready`, but after the native dispatcher drained it reverted to `inputs-changed`. Native qualification rejected `D04-json-yaml-dotenv-import:import-status-invalidated`.

**Root Cause**: `FieldEditor.Build` assigned initial TextBox text before subscribing to its deferred `TextChanged` event. That queued event arrived after construction and after `MainWindow.BuildFields` attached the editor's answer-change callback. Initializing an imported control therefore looked like a second operator edit and invalidated preparation/status.

**Resolution**: Observe synchronous `TextBox.TextProperty` changes, retaining the existing build guard and shared form owner. Initial assignments occur before subscription; later operator changes still enter the same typed-answer path. The real native host command `dotnet run --project tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj --configuration Release --no-build -- --expected-rid linux-x64 --minimum-expected-checks 10` now passes all 13 named checks, and the Desktop suite passes 64 tests.

**Why This Matters for Future Work**: A synchronous headless dispatcher drain can miss native deferred-event ordering. Control initialization is not an answer edit; native workflow proof must complement headless focus and state tests.

**References**:
- `src/Configurator.Desktop/Views/FieldEditor.cs`
- `src/Configurator.Desktop/Views/MainWindow.axaml.cs`
- `tests/Configurator.Desktop.NativeHost/Program.cs`
- `docs/internal/DESKTOP_CLIENT.md`

**Promotion Consideration**:
- [x] Stays in journal only (native control event-ordering lesson).

[2026-10-10 Europe/Brussels] — Optional worker assets must not gate core readiness

**Context**: While implementing the optional browser definition store, real published-browser verification used an Apache virtual host that denied every `definition-store/` path.

**Symptom / Observation**: The complete published interface rendered, but every configuration control stayed disabled with `Offline app preparation is incomplete.` The same application worked when discovery files were available.

**Root Cause**: Adding every store manifest entry to the worker's mandatory `cache.addAll` inventory coupled install success and workspace readiness to optional discovery. Browser component tests and package inventory checks verified separate owners but could not expose worker installation behavior.

**Resolution**: `service-worker.published.js` gates installation/status on required UI/runtime URLs only. Exact manifest-listed store URLs are read deliberately before custody, checked against SDK integrity hashes and cached as public content. Reloading the denying host activated the worker, enabled the workspace and prepared three draft artifacts without a store request. Store discovery and the selected canonical revision also reopened through the cache with Playwright offline emulation.

**Why This Matters for Future Work**: A file appearing in the SDK static-assets manifest does not make it a prerequisite for private work. Keep optional discovery failure out of core readiness, and test worker installation against actual unavailable assets in addition to component and package inventories.

**References**:
- `src/Configurator.Browser/wwwroot/service-worker.published.js:14`
- `src/Configurator.Browser/wwwroot/pwa-lifecycle.js:131`
- `docs/internal/adr/ADR-optional-definition-store.md`
- `docs/internal/OPERATIONS.md`

**Promotion Consideration**:
- [x] Stays in journal only (optional asset installation lesson; boundary already documented in the ADR).

[2026-10-11 Europe/Brussels] - MVVM picker replacement and focus require actual rendered-control signals

**Context**: The Desktop MVVM cutover replaced procedural fields and click handlers
with compiled templates, injected child viewmodels and command bindings.

**Symptom / Observation**: Headless tests that admitted a definition before
materializing the window passed, while native captures showed a blank default
artifact selector. Picker cancellation also failed to return focus despite a
valid viewmodel focus request.

**Root Cause**: Publishing the default selection before replacing ItemsSource
let a two-way selector reset erase that default. Focus arrived while the async
command still disabled the picker button; one dispatcher post was not a reliable
signal that the button had become focusable. Raising routed ClickEvent directly
does not invoke a command-bound button's action.

**Resolution**: `ArtifactPublisherViewModel.ReplaceForm` publishes the choices
inside its replacement guard before assigning their default. The regression
materializes the empty window before admission and checks its selection box and
rendered identifier. `FocusBehavior` subscribes to attachment and effective
enablement, cancels superseded requests and removes pending handlers on detach.
Control tests invoke the command resolved from the rendered button with its
CanExecute gate. Native captures await an actual resize and animation frame,
not sleeps, and inspect both top and footer at normal/minimum sizes in both themes.

**Why This Matters for Future Work**: Viewmodel state alone does not prove
two-way control initialization or command-completion focus. Exercise the real
admission order and subscribe to the precise UI readiness signal.

**References**:
- `src/Configurator.Desktop/ViewModels/ArtifactPublisherViewModel.cs`
- `src/Configurator.Desktop/Views/FocusBehavior.cs`
- `tests/Configurator.Desktop.Tests/Views/MainWindowBindingTests.cs`
- `tests/Configurator.Desktop.Tests/DesktopLocalSelectionTests.cs`
- `tests/Configurator.Desktop.NativeHost/Program.cs`

**Promotion Consideration**:
- [x] Stays in journal only; existing desktop custody/operation boundaries remain authoritative.

[2026-10-14 Europe/Brussels] — Native adoption uses the portable skill and CLI

**Context**: While reviewing Event's integration with Configurator, the user
rejected the Event-specific exporter and requested its removal. This records
Configurator's adoption contract rather than importing Event's implementation
history.

**Symptom / Observation**: A contributor needed a separate engineering project,
fixture-driven generator and compiler wrapper to maintain the integration.
The user stated: "we need a native supported way, to help maintainers produce
their correct file" and identified the Agentic Skill as that path.

**Root Cause**: The integration treated target-specific generation as a required
authoring authority instead of using the supported portable skill and native CLI.
This made adopting Configurator feel like maintaining another toolchain.

**Resolution**: The supported workflow is `configurator-integrate` with an agent
that researches the target's public declarations, schemas, validators and
synthetic examples, authors one maintained compact source, and uses native
`definition init/check/revise/build` plus synthetic preparation checks. The
contributor reviews the source, evidence and missing facts. A custom exporter,
compiler wrapper, downloader or target runtime dependency is not required.
Direct native checking exposed ambiguous `Off` and empty null scalars in the
previous serializer output. Quoting the string and writing explicit `null` made
`definition check` and `definition build --against` pass while preserving the
existing canonical digest. A general YAML serializer round trip had not proved
admission through Configurator's bounded YAML grammar.

**Why This Matters for Future Work**: The skill supplies repository-aware
guidance; the CLI supplies machine-enforced admission and preparation. A
successful compiler check does not establish target compatibility, acceptance
or apply authority. Unsupported target facts must be surfaced rather than
invented. Good adoption UX keeps those responsibilities explicit without adding
bespoke target tooling.

**References**:
- `skills/configurator-integrate/SKILL.md`
- `skills/configurator-integrate/resources/authoring.md`
- `docs/public/integrate-your-tool.md`

**Promotion Consideration**:
- [x] Documented in the public integration guide; preserve as an adoption decision.

[2026-10-16 Europe/Brussels] — Cancelled pipe reads can hang during non-owning disposal

**Context**: Native CLI lifetime work replaced synchronous execution with token-aware asynchronous I/O. A real child process consumed more than a pipe's capacity while stdin remained open, then received SIGTERM or Ctrl+C.

**Symptom / Observation**: The work token cancelled and the pending read threw, but the child never delivered its final receipt or exited. In-memory cancellation tests passed; all four native signal variants timed out.

**Root Cause**: The Unix standard-stream adapter wrapped inherited descriptors with non-owning `SafePipeHandle` objects. Cancellation reached `ReadAsync`, but disposing that asynchronous pipe wrapper stalled. The hang occurred during cleanup, not cancellation registration. Console fallback also cannot interrupt a pending terminal read.

**Resolution**: The invocation owns each inherited Unix handle through the same safe-handle object shared with its stream. Redirected pipes use asynchronous pipe I/O; ordinary files retain the console fallback. Terminal-backed `--input -` rejects before reading. The exact command `dotnet test --project tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj --configuration Release -- --minimum-expected-tests 1 --no-progress` passed all 105 tests, including the native signal and terminal cases. Commit: `d6ba9739ee3868e124b99c8c1c5f00e75fc29f15`.

**Why This Matters for Future Work**: Cancellation, disposal and final-delivery lifetimes need separate assertions. A cancelled task does not prove its process can release native resources. Keep the stdin producer open during process tests; closing it would hide this defect. This evidence is Linux-specific, not proof of Windows/macOS behavior.

**References**:
- `src/Configurator.Cli/Program.cs`
- `tests/Configurator.Cli.Tests/SetupCliProgramTests.cs`
- `docs/internal/adr/ADR-cli-command-runtime.md`
- https://learn.microsoft.com/en-us/dotnet/api/system.io.pipes.namedpipeclientstream.-ctor?view=net-10.0

**Promotion Consideration**:
- [x] Runtime ADR records the ownership decision; retain the debugging evidence here.

[2026-10-19 Europe/Brussels] - Sequential cleanup needs all-owner invalidation evidence

**Context**: CTO review of the Browser production-v1 plan traced consent, shared edit revisions and export ownership without implementing fixes or running product tests.

**Symptom / Observation**: `ConfigurationEditor.InvalidateOutputAsync` removes artifact UI entries, then awaits each artifact's disposal in sequence. Holding the first cleanup delays reaching later owners. The existing lifecycle regression asserts artifact counts/status after release, while its JS fake models cleanup completion but not private bytes or open/id/generation behavior.

**Root Cause**: Removing UI references, invalidating each output owner and completing asynchronous resource cleanup are different transitions. A one-artifact fake that only delays disposal cannot establish that all detached outputs lose authority before the first await, nor that replacement output retains the correct bytes.

**Resolution**: No runtime fix is claimed. The revised plan requires synchronous invalidation of the entire detached artifact set before awaited cleanup, plus a failing two-artifact regression. It must assert stale-capability rejection while the first cleanup remains held and verify replacement content afterward, using real form/Core objects and a boundary fake faithful to the actual JS generation contract. Cleanup failure and replacement orderings remain required. Product verification is pending.

**Why This Matters for Future Work**: In multi-resource privacy cleanup, verify every owner's authority before releasing the first asynchronous gate. DOM counts and final status do not prove byte or capability safety. An already completed external clipboard/download transfer remains outside revocation guarantees.

**References**:
- `src/Configurator.Browser/Components/Configuration/ConfigurationEditor.razor.cs:343`
- `src/Configurator.Browser/Components/Configuration/ConfigurationEditor.razor.cs:411`
- `src/Configurator.Browser/BrowserArtifactExport.cs`
- `src/Configurator.Browser/wwwroot/browser-artifacts.js`
- `tests/Configurator.Browser.Tests/BrowserWorkspaceLifecycleTests.cs:37`
- `docs/internal/adr/ADR-browser-answer-intent-and-denial.md`
- Source revision: `37bfa9b492f54f0e746150edc9a624ad668774b3`.

**Promotion Consideration**:
- [x] Stays in journal only while implementation evidence is pending; the related ADR remains proposed, not an accepted new policy.

[2026-10-19 Europe/Brussels] - HTML number controls can conceal invalid answer drafts

**Context**: Browser answer-integrity implementation reached actual published Chromium 153 after the component suite passed.

**Symptom / Observation**: Trusted entry of `1e` into an optional numeric control produced DOM value `""` with `validity.badInput === true`. The shared parser saw absence, and complete preparation incorrectly succeeded. bUnit's event boundary preserved the supplied test string and did not reproduce browser number-input sanitization.

**Root Cause**: `ConfigurationField.razor` used an HTML number input for a string-backed draft. Browser sanitization happened before the event reached the shared typed conversion owner, so malformed text and deliberate absence became indistinguishable.

**Resolution**: Keep raw drafts in text inputs with numeric/decimal input-mode hints, then use the shared parser for validity. Actual Chromium now retains `1e`, marks the input invalid and rejects preparation with no artifact. The exact command `dotnet test --project tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj --configuration Release --verbosity quiet -- --minimum-expected-tests 1 --no-progress` passed 150 cases; a freshly published package also preserved empty values, false and zero in revealed and downloaded JSON.

**Why This Matters for Future Work**: A component fake can test parser and event ordering without implementing the browser's native control normalization. Verify malformed drafts on the real platform before claiming that an HTML input type preserves typed-answer intent.

**References**:
- `src/Configurator.Browser/Components/Configuration/ConfigurationField.razor`
- `src/Configurator.Presentation/Presentation/DefinitionScalarEditing.cs`
- `tests/Configurator.Browser.Tests/BrowserCollectionWorkflowTests.cs`
- `docs/internal/PRESENTATION_STATE.md`

**Promotion Consideration**:
- [x] Stays in journal only; the shared draft contract is documented in the presentation anchor.

---

[2026-10-20 Europe/Brussels] — Held input callbacks need a workspace revision fence

**Context**: While implementing guided configuration and consented credential entry, the Browser had to reject fill notifications retained across workspace changes. Secret controls and shared editing already checked current consent.

**Symptom / Observation**: A component regression retained the production-generated input callback, revoked consent, enabled it again and invoked the old callback. It published a synthetic secret even though the callback came from the earlier workspace state. `HeldFillCannotCrossWorkspaceInvalidation` now covers reconsent, intervening edits, form replacement and disposal.

**Root Cause**: The event handler read mutable component `Form` and `Path` properties when invoked. A currently true `CanEdit` result established present permission, not that the event belonged to the current answer revision or form. Stable control IDs alone could not establish that relationship.

**Resolution**: Each rendered scalar callback captures its form, copied literal path and input revision. The component rejects a disposed owner or mismatched form, path or revision before calling the existing shared typed edit and permission checks. Commit `d85af1a` records the implementation. The regression obtains the actual generated callback through a test subclass and standard render builder, without replacing the editing owner or reflecting private methods. The executed command `dotnet test --project tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj --configuration Release --verbosity quiet -- --minimum-expected-tests 176 --no-progress --no-ansi`, with `TMPDIR="$HOME/.cache/agent-tmp"`, passed all 176 cases, including the nine credential-entry cases. Real Browser checks also confirmed absent denied controls and empty reconsent; this is not a claim about a particular password-manager extension.

**Why This Matters for Future Work**: Permission can return to the same Boolean state while the workspace has changed. Retain an actual emitted callback when testing delayed input, and bind it to the owning form and revision rather than relying only on current consent or DOM identity.

**References**:
- `src/Configurator.Browser/Components/Configuration/ConfigurationField.razor:99`
- `src/Configurator.Browser/Components/Configuration/ConfigurationField.razor.cs:166`
- `tests/Configurator.Browser.Tests/BrowserCredentialEntryTests.cs:34`
- `docs/internal/LAUNCH_CONTRACT.md`
- `docs/internal/PRESENTATION_STATE.md`
- Local commit: `d85af1a`

**Promotion Consideration**:
- [x] Stays in journal only; the production state and launch contracts already own the invariant.

[2026-10-24 Europe/Brussels] — Drain queued long-task records before observer teardown

**Context**: Browser editor qualification measured trusted input through rendered
completion, including warmed main-thread long tasks.

**Symptom / Observation**: A controlled 80 ms trusted callback was absent from
all four observations using the original teardown. Draining pending records
detected the long task in all four matching observations.

**Root Cause**: The completion callback disconnected `PerformanceObserver`
before its queued long-task records were delivered. A zero result described
an undrained observer, not necessarily an uninterrupted interaction.

**Resolution**: Collect `takeRecords()` before `disconnect()`, retaining delivered
entries and filtering against the interaction boundary. Preserve the original
samples, invalidate their zero-long-task interpretation and requalify the final
package with the corrected observer. The controlled probe and exact old/new
adapters are retained in task-owned evidence; this is a measurement correction,
not a product telemetry feature.

**Why This Matters for Future Work**: Validate a performance observer with a
known positive control before treating absence of entries as acceptance.
Rendered completion and observer delivery are separate events.

**References**:
- `docs/internal/OPERATIONS.md`
- `.omo/evidence/browser-ui-ux-redesign/observer-drain-probe.json`
- `.omo/evidence/browser-ui-ux-redesign/observer-teardown-correction.json`

**Promotion Consideration**:
- [x] Stays in journal only; browser qualification owns the measurement protocol.

[2026-10-25 Europe/Brussels] - Linux availability does not select a native ABI

**Context**: The first cross-host CLI workflow reached actual publication tests
after the pinned workload manifests were initialized.

**Symptom / Observation**: Linux x64 passed, but Linux Arm64 failed twelve CLI
cases involving installation. The post-installation fault callback never ran.
A literal ABI regression on the x64 workstation expected the Arm64 directory
flags `573440` but observed the inherited x64 value `720896`.

**Root Cause**: The writer correctly used architecture-independent `statx`, but
its `open` flag constants were x64-specific. Linux Arm64 assigns different
directory and no-follow bits, and anonymous-file flags include the directory bit.
The operating-system availability check could not establish that those values
matched the executing process.

**Resolution**: Commit `d0fe5d8` selects flags from the process architecture.
The Artifacts owner passed 48 tests and the CLI owner passed 138 locally:

```bash
dotnet test --project tests/Configurator.Artifacts.Tests/Configurator.Artifacts.Tests.csproj --configuration Release --verbosity quiet -- --minimum-expected-tests 1 --no-progress
dotnet test --project tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj --configuration Release --verbosity quiet -- --minimum-expected-tests 1 --no-progress
```

The two literal ABI cases use independent interface requirements; actual-host CI
remains the separate proof for Arm64 filesystem behavior.

**Why This Matters for Future Work**: A portable executable, successful build,
or positive capability report does not prove a native ABI. Qualify real
publication on each claimed architecture and keep interface-value regressions
alongside filesystem invariants.

**References**:
- `src/Configurator.Artifacts/UnixProtectedArtifactWriter.cs:15`
- `tests/Configurator.Artifacts.Tests/ProtectedArtifactWriterTests.cs:16`
- `docs/internal/PROTECTED_ARTIFACTS.md`
- Commit: `d0fe5d8`

**Promotion Consideration**:
- [x] Stays in journal only; the protected-output guide owns the ABI and source register.

[2026-10-25 Europe/Brussels] - Negative process-group operands need an option boundary

**Context**: Standalone CI passed native packages and product suites, then twice
reported a runner shutdown during ReleaseEngineering tests.

**Symptom / Observation**: Both shutdowns occurred about four minutes into that
suite. The local util-linux host completed the same tests; Ubuntu uses a different
signal utility. A safe strict-wrapper regression recorded four arguments across
TERM/KILL calls where six unambiguous arguments were required.

**Root Cause**: `MainCommand` supplied a negative group identifier directly after
the signal option. That left option parsing ambiguous. The procps maintainers
document a hazard in this form; no actual broad signal is needed to reproduce
the missing argument boundary.

**Resolution**: Delimit the owned negative group with `--` before invoking the
external utility. Keep the isolated group, TERM/KILL order and existing timeout
and descendant-exit assertions. The regression refuses ambiguous arguments
before forwarding anything to the native utility, protecting its own host.

**Why This Matters for Future Work**: Treat negative command operands as data,
not another option. A successful run against one distribution's utility does
not qualify another implementation's parser.

**References**:
- `eng/release/src/Configurator.ReleaseEngineering/MainCommand.cs`
- `eng/release/tests/Configurator.ReleaseEngineering.Tests/ReleaseMainVerificationTests.cs`
- `docs/internal/OPERATIONS.md#pr-ci-repair-verification-2026-10-25`

**Promotion Consideration**:
- [x] Stays in journal only; Operations owns source provenance and execution evidence.

[2026-11-01 Europe/Brussels] — Bound inverse overlap work by source-path depth

**Context**: Integrated Browser qualification compared a tiny synthetic Environment
file against the bundled Event definition under explicit workspace consent.

**Symptom / Observation**: The comparison refused with `inverse-limit` before
publishing a report. A Core regression reproduced that result against the exact
Browser family and canonical digest, independently of browser automation.

**Root Cause**: Inverse compilation compared each copied source path with every
previous assignment. Hundreds of independent, flat paths exhausted the bounded
inverse-work counter before file parsing. A smaller imported file could not
reduce this definition-compilation cost.

**Resolution**: Use a compilation-local ordinal segment index, charging the
existing budget for each traversed segment. Preserve duplicate,
ancestor/descendant, selector and repeated-row scope rules. The actual Event
regression and all 15 strict-import cases pass; the full Release Core,
Presentation and Browser suites passed 303, 276 and 334 tests respectively.
Executed commands were `dotnet test --project tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj --configuration Release`,
the corresponding Presentation project command and the corresponding Browser
project command. No budget was raised and no warning or test was suppressed.
Fresh actual-package requalification remains separate from these suite passes.

**Why This Matters for Future Work**: A resource-limit failure can expose
incidental algorithmic cost rather than an intentionally unsupported format.
Reproduce it with the admitted definition before weakening a limit or changing
whole-file import authority. Count actual bounded work, not an obsolete scan.

**References**:
- `src/Configurator.Core/Definitions/DefinitionImportProjection.cs`
- `tests/Configurator.Core.Tests/Definitions/DefinitionImportAssessmentTests.cs`
- `tests/Configurator.Core.Tests/Definitions/DefinitionImportTests.cs`
- `docs/internal/IMPORT_COMPARISON.md`
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`

**Promotion Consideration**:
- [x] Stays in journal only; the import contract owns the algorithm and limits.

---

[2026-11-01 Europe/Brussels] — Measure input feedback on one monotonic clock

**Context**: Published Browser qualification retained forty samples per direction
and CPU rate, separate first-use costs and five warmups per direction.

**Symptom / Observation**: A consistency audit found one negative feedback value,
-1.568 ms, among 960 observations. A separate activation sample also contained a
real 73 ms long task; the invalid clock record did not explain away that task.

**Root Cause**: The sampler subtracted event-time `performance.now()` from the
timestamp supplied to `requestAnimationFrame`. That frame timestamp can predate
an input dispatched later within the same frame.

**Resolution**: Read `performance.now()` inside the first animation-frame callback
as well as at trusted-event capture. Reject nonfinite, negative or misordered
sample clocks rather than clamping them. Preserve the original cohort and rerun
the complete declared cohort after correcting instrumentation. The corrected
candidate's 960 measured records, 120 warmups and 24 first-use observations remain
retained. Measured feedback maxima were 33.1/132.7 ms at 1x/4x, with no warmed
1x task over 50 ms. These are scoped technical observations, not operator-study
or physical-device results.

**Why This Matters for Future Work**: A plausible percentile can hide an invalid
measurement clock. Audit individual records and retain failures before making
performance claims; never delete an inconvenient sample or infer a speedup from
different measurement methods.

**References**:
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`
- `.tmp/browser-ux-simplification/final-interaction-performance-before-activation-correction.json`
- `.tmp/browser-ux-simplification/final-interaction-performance-corrected-clock.json`

**Promotion Consideration**:
- [x] Stays in journal only; task-owned instrumentation is not product tooling.

---

[2026-11-01 Europe/Brussels] — Explicit browser tasks separate work from source custody

**Context**: Actual-package Developer qualification crossed managed source
admission, JavaScript editor construction and provisional document parsing.

**Symptom / Observation**: The retained final-package cohort contained a warmed
53 ms task. A separate reproduced 57 ms task joined about 34.9 ms of managed work
with 18.0 ms of editor work; it was not the same warmed sample. Later, a valid
256 KiB document produced 51.1 ms first-use Preview feedback.

**Root Cause**: Awaited interop does not itself promise a rendering or task
boundary. Source admission and DOM construction could share one browser task,
and Preview could finish bounded synchronous parsing before its busy state
painted. Adding a yield after source acquisition also creates an ownership
window that a finalizer alone cannot retire promptly.

**Resolution**: Reuse the existing rendering module. Mounting yields after
admission, retains one alias to its acquired byte array and clears it immediately
on retirement as well as normal completion. Preview acknowledges work before
acquiring source and uses the document session's existing cooperative publication
yield after source bytes are cleared. Captured leases are checked after yields.
The full Release Browser suite passes 342/342 with
`dotnet test --project tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj --configuration Release`.
The source-mount build's complete 960-sample cohort passed without removing the
earlier failure. The later Preview caller change requires its own exact-package
timing evidence; native suite passes are not that evidence.

**Why This Matters for Future Work**: Individually small managed and JavaScript
steps can exceed a task budget when joined. Choose an explicit browser boundary,
not an assumed effect of `await`, and reassess private buffer/candidate retirement
at each new suspension point. Controlled held-boundary tests prove stale-work
rejection without timing sleeps.

**References**:
- `src/Configurator.Browser/Components/Configuration/ConfigurationDeveloper.razor.cs:119`
- `src/Configurator.Browser/Components/Configuration/ConfigurationDeveloper.razor.cs:346`
- `src/Configurator.Browser/Components/Configuration/ConfigurationDeveloper.razor.cs:650`
- `src/Configurator.Browser/wwwroot/configuration-rendering.js:1`
- `src/Configurator.Presentation/Presentation/DefinitionDocumentSession.cs:182`
- `tests/Configurator.Browser.Tests/BrowserDeveloperEditingTests.cs`
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`

**Promotion Consideration**:
- [x] Stays in journal only; `docs/internal/BROWSER_UI.md` owns the current mechanism.

[2026-11-01 Europe/Brussels] — Renderer scheduling can distort interaction timing

**Context**: Exact-package Browser UX qualification retained intermittent normal
input and Developer recovery timing failures after source-level corrections.

**Symptom / Observation**: A scalar trace measured a 61.283 ms task with only
36.842 ms of thread time. A matched CPU-profile interval had landed on a trivial
Value getter; it did not prove that getter consumed the full wall interval.
`chrt -p 553608` then identified the task-owned renderer as `SCHED_IDLE`.

**Root Cause**: This renderer's scheduling environment was not normal-priority
execution. Wall-clock task/paint latency includes time when a renderer thread
does not execute; a sampled source frame alone cannot distinguish that interval
from computation. This finding does not attribute every historical stall to
one cause or establish how the renderer originally acquired that policy.

**Resolution**: Changed only the owned renderer threads with
`chrt --all-tasks --other --pid 0 553608`; `chrt -p 553608` then reported
`SCHED_OTHER`, priority 0. The identical final WASM passed the complete unchanged
960-sample normal cohort and targeted 40-cycle 1x Cancel/Reopen recheck, retaining
all earlier failures. Native Browser 345/345 and package Architecture 77/77
passes remain separate evidence; no product code or timing threshold changed.

**Why This Matters for Future Work**: Record renderer scheduling and compare
wall with thread time before optimizing a sampled frame for an unexplained
stall. Correct a demonstrated qualification-environment defect, retain the
before/after observations, and rerun the affected gate without deleting outliers.
Normal workstation timing still does not replace human or physical-device study.

**References**:
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`
- `.tmp/browser-ux-simplification/remaining-scalar-thread-trace.json`
- `.tmp/browser-ux-simplification/final-normal-scheduling-performance.json`
- `.tmp/browser-ux-simplification/final-normal-scheduling-cancellation.json`

**Promotion Consideration**:
- [x] Stays in journal only; the execution report owns the bounded environment evidence.

[2026-11-01 Europe/Brussels] — Close build-lock descriptors before starting compiler servers

**Context**: Parallel browser UX implementation needed serialized native builds
because shared Razor/MSBuild outputs produced file-sharing failures.

**Symptom / Observation**: Queued builds remained blocked after the command that
acquired the lock exited. `lslocks -o PID,COMMAND,PATH` identified the persistent
`VBCSCompiler` process as the holder of the task's lock, rather than `flock`.

**Root Cause**: Plain `flock lockfile dotnet ...` lets child processes inherit
the open lock descriptor. A persistent compiler server can retain it beyond the
build command's lifetime, including while serving another checkout.

**Resolution**: Use `flock --close lockfile dotnet ...`. Cancelled only owned
queued waiters and moved them to a fresh coordinated lock after confirming no
Configurator build remained active. The shared compiler was also serving other
work, so it was not forcibly terminated. `lslocks` then showed only the active
`flock` owner and queued waiters on the replacement lock; build/test outcomes
remain separately recorded in the execution report.

**Why This Matters for Future Work**: Serialize shared build outputs without
letting long-lived compiler processes retain the serialization lease. Check the
actual lock holder before treating silence as a slow test or killing a server.

**References**:
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`
- `PROJECTS.md`

**Promotion Consideration**:
- [x] Stays in journal only; a tool-operation lesson, not a product policy.

[2026-11-02 Europe/Brussels] — Focus-driven layout changes can swallow a pointer action

**Context**: Final published-browser qualification followed moving secondary
editor tools below the active configuration panel.

**Symptom / Observation**: One pointer click on Form after opening Developer did
not switch modes. Capture showed pointer-down on Form's label, then pointer-up
and click on the surrounding disclosure. The button moved 55.5 px during focus
transfer, although the browser automation reported a successful click.

**Root Cause**: Configure focus fell back to a visually hidden workspace heading
while Developer was mounted. A `:focus` rule revealed that heading in normal
flow. Pointer-down focused Form and hid the heading again, moving everything
below it before pointer-up. This was a layout/focus interaction, not a stale
answer generation or a renderer deadlock.

**Resolution**: Resolve focus to the currently mounted Form or Developer heading;
keep the workspace label non-focusable. The native focus-owner regression failed
against the old target, then the full Browser suite passed 366/366. The published
correction retained Form as the down/up/click target across repeated round trips.
Later accessibility work has separate package identities and verification.

**Why This Matters for Future Work**: A pointer command's success does not prove
the intended control received its click. When focus changes geometry, compare
down/up targets and test the actual surface. Prefer a stable visible destination
heading over revealing a hidden label in document flow.

**References**:
- `src/Configurator.Browser/Components/Configuration/ConfigurationEditor.razor.cs`
- `tests/Configurator.Browser.Tests/BrowserConfigurationNavigationTests.cs`
- `docs/internal/reports/BROWSER_UX_SIMPLIFICATION_EXECUTION.md`
- `.tmp/browser-ux-simplification-revision5/developer-return-pointer-red.json`
- `.tmp/browser-ux-simplification-revision5/developer-return-pointer-green.json`

**Promotion Consideration**:
- [x] Stays in journal only; the owning UI contract documents stable panel focus.

[2026-11-02 Europe/Brussels] — Masked text changes are not secret input changes

**Context**: Schema-driven secret controls added deliberate reveal/copy and preservation of the existing secret when a replacement exceeds the bounded terminal buffer.

**Symptom / Observation**: The full Terminal suite passed 135/138 cases. Three existing scalar/list/nested masked correction cases failed after replacing invalid input with a valid value of the same length; `CommitField()` still returned false.

**Root Cause**: `SetupTerminalWindow` observed `TextField.ValueChanged`, but the text stored in the control is a mask. Equal-length secret replacements produce identical mask text, so the control does not emit a value change. The previous clear-before-replace sequence accidentally forced notification while also erasing the old value on rejected replacement. Revealing text is a visual change and must not count as an answer edit either.

**Resolution**: `SetupSecretTextField.SensitiveInputChanged` now reports bounded buffer mutations separately from rendered text. Reveal does not emit this event; rejected replacement preserves both buffer and display. Release build passed with zero warnings/errors. `dotnet run --project tests/Configurator.Terminal.Tests/Configurator.Terminal.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/(SetupTerminalGuiAdapterTests)|(SetupTerminalSecretGenerationTests)/*" --minimum-expected-tests 1` passed 56/56 cases in 3.088s after the fix.

**Why This Matters for Future Work**: A redacted or formatted UI projection cannot serve as the change detector for its underlying value. Keep model mutation notifications independent of masked text and visual disclosure state.

**References**:
- `src/Configurator.Terminal/SetupSecretTextField.cs:49`
- `src/Configurator.Terminal/SetupTerminalWindow.cs:188`
- `tests/Configurator.Terminal.Tests/SetupTerminalGuiAdapterTests.cs:128`
- `tests/Configurator.Terminal.Tests/SetupTerminalSecretGenerationTests.cs:18`
- `docs/internal/TERMINAL_CLIENT.md`

**Promotion Consideration**:
- [x] Stays in journal only; the terminal owner documents the current implementation.

[2026-11-02 Europe/Brussels] — Consent clearing must not permanently disable explicit generation

**Context**: The actual published Browser secret workflow revokes consent by clearing secret leaves and recording their omission.

**Symptom / Observation**: Re-enabling consent left every Generate action disabled even though the workspace again permitted secret entry. Existing consent tests proved clearing, but did not exercise renewed consent followed by generation.

**Root Cause**: Generation eligibility rejected both omitted ancestors and the field itself. Explicit generation is a deliberate new value for an omitted leaf; an omitted parent still represents an absent structure that generation must not recreate implicitly.

**Resolution**: Presentation and CLI reject only strict omitted ancestors. `RenewedConsentAllowsExplicitGenerationWithoutRestoringClearedSecrets` failed before the fix; it and `ExplicitGenerationSuppliesAnOmittedLeaf` now pass in the complete 294-case Presentation and 258-case CLI suites. The final published Browser re-enabled generation after consent renewal while old values stayed cleared.

**Why This Matters for Future Work**: Test recovery after a privacy transition as well as the clearing transition. Omission of a leaf and omission of its containing structure have different mutation semantics.

**References**:
- `src/Configurator.Presentation/Presentation/DefinitionSecretOperation.cs`
- `src/Configurator.Cli/SetupCliSecretHandlers.cs`
- `tests/Configurator.Presentation.Tests/DefinitionSecretOperationTests.cs`
- `tests/Configurator.Cli.Tests/SetupCliSecretTests.cs`
- `docs/internal/OPERATIONS.md#schema-driven-secrets-qualification-2026-11-02`

**Promotion Consideration**:
- [x] Shared workspace and CLI contracts document the stable eligibility rule.

[2026-11-02 Europe/Brussels] — Probe observations need compiler-owned seams

**Context**: The architecture refactor moves and decomposes import owners while preserving the existing retention measurements.

**Symptom / Observation**: The import probe targets depended on exact private source statements, generated alternate compiler inputs and rejected missing or duplicate text anchors. A harmless rename or extraction could therefore break measurement without changing the measured lifecycle.

**Root Cause**: Instrumentation encoded its ownership relationships as source-text searches rather than compiler-checked references. Native callbacks also used string-based AppContext lookups, and Terminal inspection relied on private reflection.

**Resolution**: Conditional internal hooks and typed engineering bridges now observe the same read, task, proposal, disposal and clearing events. Friend access and probe source inclusion exist only in explicitly instrumented builds. An isolated Linux Desktop candidate completed six warmups and twenty measured compare/clear cycles; all final owner vectors confirmed disposal, cleared input and no retained weak owners. The ordinary binary check `dotnet run --project tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/StandaloneArchitectureTests/CompiledProductClosureHasNoEventOrTestDependency" --minimum-expected-tests 8` passed all eight owners. These observations do not qualify other hosts, Browser publication or a release performance budget.

**Why This Matters for Future Work**: Preserve the measured events and fixture identity when changing instrumentation. Compiler-owned seams make caller migrations explicit; separate output directories and compiled exclusion checks prevent diagnostic listeners from becoming production retention paths. The related synchronization decision retains one object/Monitor domain across aliases rather than changing only its field type.

**References**:
- `eng/configurator/ImportComparisonMemoryProbe.targets`
- `eng/configurator/NativeImportComparisonProbe.targets`
- `eng/configurator/NativeImportComparisonProbe.cs`
- `docs/internal/IMPORT_COMPARISON.md`
- `docs/internal/adr/ADR-domain-vocabulary-and-workspace-ownership.md`

**Promotion Consideration**:
- [x] Stays in journal; the import procedure and ownership ADR carry the current contract.

[2026-11-02 Europe/Brussels] — Delayed bUnit navigation needs renderer dispatch

**Context**: While implementing Browser internal discard dialogs, the launch-route test moved from immediate JavaScript confirmation to an awaited Mud dialog.

**Symptom / Observation**: Navigation history reported success and `NavigationManager.Uri` changed, while the rendered definition remained at revision 1. A method-only first-chance trace identified `Dispatcher.AssertAccess` through `Router.Refresh`, `Router.OnLocationChanged`, `NavigationManager.NotifyLocationChanged` and bUnit's delayed navigation continuation. The renderer's unhandled-exception task remained empty.

**Root Cause**: With installed bUnit 2.8.6, the delayed location-guard continuation notified the Router outside its renderer dispatcher. This external test navigation boundary failed before the application's location-change listener received the update; extending render waits could not fix it.

**Resolution**: The affected scenario uses `RendererNavigationManager`, an external navigation boundary that executes the actual location-changing guards and location notification on the renderer dispatcher, with an awaited completion task. The test checks cancellation preserving the old workspace and confirmation replacing it. Temporary exception probes were removed. `dotnet run --project tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj --configuration Release --no-build -- --minimum-expected-tests 394` passed 394/394 with none skipped.

**Why This Matters for Future Work**: A succeeded simulated URL change is not evidence that the Router was notified. Diagnose the external navigation boundary before changing production lifecycle or weakening stale-workspace assertions. Rendered component handle disposal also differs from removing the real component subtree; lifecycle tests must exercise renderer-managed disposal.

**References**:
- `tests/Configurator.Browser.Tests/Fixtures/RendererNavigationManager.cs`
- `tests/Configurator.Browser.Tests/Navigation/LaunchRouteTests.cs`
- `tests/Configurator.Browser.Tests/Navigation/BrowserDiscardDialogTests.cs`
- `tests/Configurator.Browser.Tests/Configuration/BrowserConfigurationWorkflowTests.cs`

**Promotion Consideration**:
- [x] Stays in journal; re-evaluate the boundary when upgrading bUnit.

[2026-11-04 Europe/Brussels] — Global validation errors have no field ownership

**Context**: Deployment-aware configuration adds whole-workspace diagnostics when recipe/scope selection is invalid or unresolved.

**Symptom / Observation**: Two existing Event form scenarios crashed while calculating progress because a Core diagnostic had an empty `FieldId`. The same diagnostic is valid independently of any editable field.

**Root Cause**: `DefinitionFormFacts.CountProgress` converted every diagnostic into a field path through the form index. That index contains declared fields, whereas admission, resource-limit and context diagnostics can describe the workspace itself.

**Resolution**: Global diagnostics map to the root `DefinitionPath`; field diagnostics retain their existing indexed paths. Section filtering checks actual ownership rather than indexing an empty field. `dotnet test --project tests/Configurator.Presentation.Tests/Configurator.Presentation.Tests.csproj --configuration Release --no-build --verbosity quiet -- --minimum-expected-tests 1` passed 318/318 with no skips after the fix, including the Event and context cases.

**Why This Matters for Future Work**: A value-safe global error must remain actionable without inventing field ownership. Adding a new Core error code can reveal a client indexing assumption even when validation itself fails closed correctly; progress and correction summaries need a workspace-level path.

**References**:
- `src/Configurator.Presentation/Form/DefinitionFormFacts.cs:94`
- `tests/Configurator.Presentation.Tests/Form/EventDefinitionFormTests.cs:10`
- `tests/Configurator.Presentation.Tests/Form/DefinitionConfigurationContextTests.cs`
- `docs/internal/PRESENTATION_STATE.md`

**Promotion Consideration**:
- [x] Stays in journal; the shared state contract remains the implementation authority.

[2026-11-11 Europe/Brussels] — Linux Avalonia pickers need UseManagedSystemDialogs()

**Context**: Enabling real file and folder pickers on Linux X11 and Wayland desktop sessions in `Configurator.Desktop` during Open/Save unification.

**Symptom / Observation**: Unconfigured `UsePlatformDetect()` desktop lifetimes invoke host DBus portal / GTK / `libEGL` dialogs when `StorageProvider` opens a picker, failing or crashing in minimal X11/Xvfb/Wayland sessions. Simultaneously, attempting to reference a standalone `Avalonia.Dialogs` NuGet package on `Avalonia 12.1.6` is redundant.

**Root Cause**: `Avalonia 12.1.6` already bundles managed dialogs inside the base `Avalonia` package, but `.UseManagedSystemDialogs()` must be opt-in enabled on `AppBuilder` in `Program.cs` so desktop storage providers use Avalonia's managed theme-aware dialogs rather than native host portals.

**Resolution**: Enabled `.UseManagedSystemDialogs()` in `src/Configurator.Desktop/Program.cs` without modifying `Directory.Packages.props`. `AvaloniaStorageDialogService` and `Desktop.Tests` headless storage pickers pass under `Release` (`413/413`).

**Why This Matters for Future Work**: Do not add a separate `Avalonia.Dialogs` package pin for Avalonia `>= 12.x`; configure `.UseManagedSystemDialogs()` in `AppBuilder` and keep `IStorageDialogService` isolated behind explicit `FileTypeFilter` and UI titles.

**References**:
- `src/Configurator.Desktop/Program.cs`
- `src/Configurator.Desktop/Services/AvaloniaStorageDialogService.cs`
- `docs/internal/DESKTOP_CLIENT.md`

**Promotion Consideration**:
- [x] Documented in `docs/internal/DESKTOP_CLIENT.md`.

[2026-11-11 Europe/Brussels] — MSBuild embedded store generation must isolate --schema

**Context**: Embedding compiled `store/` assets into `Configurator.Presentation.dll` via `GenerateStoreAssets` in `src/Configurator.Presentation/Configurator.Presentation.csproj`.

**Symptom / Observation**: Invoking `BuildDefinitionStore.cs --write` inside an MSBuild target without `--schema` overwrites tracked `schemas/definition-store-curation.schema.json` on ordinary builds, creating working-tree churn and potential parallel build races.

**Root Cause**: `BuildDefinitionStore.cs` defaults `--schema` to the repository-tracked schema path unless `--schema <path>` redirects schema emission elsewhere.

**Resolution**: Both direct `<Exec>` and `<BuildCaptureTask>` invocations in `src/Configurator.Presentation/Configurator.Presentation.csproj` now write `--schema` to `$(BaseIntermediateOutputPath).../embedded-store.curation.schema.json`.

**Why This Matters for Future Work**: Any build target calling `BuildDefinitionStore.cs --write` must redirect `--schema` into an intermediate `obj/` path so ordinary compilation never mutates versioned schemas.

**References**:
- `src/Configurator.Presentation/Configurator.Presentation.csproj:11`
- `docs/internal/PACKAGING.md`

**Promotion Consideration**:
- [x] Documented in `docs/internal/PACKAGING.md`.

[2026-11-11 Europe/Brussels] — Presentation collection ViewModels must marshal to UI SynchronizationContext

**Context**: Implementing `StoreCatalogViewModel` (`ObservableCollection<StoreProjectCardViewModel>`) in framework-agnostic `Configurator.Presentation` for both Avalonia Desktop and unit tests.

**Symptom / Observation**: Updating an `ObservableCollection<T>` after an asynchronous continuation (`await ...ConfigureAwait(false)`) runs on a ThreadPool thread, breaking Avalonia UI thread-affinity assumptions if a UI thread awaits or triggers reload concurrently.

**Root Cause**: `Configurator.Presentation` intentionally takes zero Avalonia or WinUI dispatcher dependencies, so relying on `ConfigureAwait(false)` before mutating UI-bound `ObservableCollection<T>` instances leaks ThreadPool resumes into bindings.

**Resolution**: `StoreCatalogViewModel` captures `SynchronizationContext.Current` on construction and posts/executes `ObservableCollection<T>` updates back on that UI context when non-null.

**Why This Matters for Future Work**: Shared Presentation ViewModels exposing bindable observable collections over async providers should marshal collection mutations via captured `SynchronizationContext` rather than adding UI-framework dispatcher dependencies or mutating collections from arbitrary Task continuations.

**References**:
- `src/Configurator.Presentation/Store/StoreCatalogViewModel.cs`
- `tests/Configurator.Presentation.Tests/Store/StoreCatalogViewModelTests.cs`
- `docs/internal/DESKTOP_CLIENT.md`

**Promotion Consideration**:
- [x] Documented in `docs/internal/DESKTOP_CLIENT.md`.

[2026-11-13 Europe/Brussels] - Oversized dialog fixtures can hide native footer clipping

**Context**: Output-guidance implementation added a paged Terminal task chooser. Public canonical input admitted five tasks, and the 64-task headless traversal passed.

**Symptom / Observation**: Actual 80x24 and 120x40 English/Arabic screens showed four tasks and a blank fifth row. Source, loaded binary identity and public CLI inspection ruled out an assumed four-option source; stale output was not established.

**Root Cause**: The chooser used `AddButton` for a default-height Cancel control, which reserved a managed footer in its constructor-sized dialog. The traversal fixture forced height 20, concealing clipping at the real constructor size.

**Resolution**: Use the existing review dialog's ordinary one-row, shadow-free Cancel control after the task/page rows, without increasing dialog height. Constructor-sized five/64-task and existing chooser cases passed with `dotnet run --project tests/Configurator.Terminal.Tests/Configurator.Terminal.Tests.csproj -c Release --no-build -- --treenode-filter "/*/*/TerminalOutputGuidanceTests/(AllSixtyFourTasksStayVisibleWithinPagesAndLastTaskCanBeChosen)|(FiveTaskConstructorLayoutKeepsLastTaskAndCancelSeparate)|(KeyboardTaskChoiceOpensReviewWithoutChangingAnswers)" --minimum-expected-tests 10`. Four fresh native grids then showed all five tasks and separate Cancel; the fifth task opened review and cancellation left answers unchanged.

**Why This Matters for Future Work**: Test the production constructor's geometry against host size. A larger test frame can prove navigation while missing real viewport clipping; native observation remains separate from headless coverage.

**References**:
- `src/Configurator.Terminal/Views/TerminalWindow.Editing.cs:555`
- `tests/Configurator.Terminal.Tests/Workflow/TerminalOutputGuidanceTests.cs`
- `docs/internal/TERMINAL_CLIENT.md`
- `dev/active/output-guidance-and-value-transfer/output-guidance-and-value-transfer-context.md`

**Promotion Consideration**:
- [x] Stays in journal only (native footer and fixture-geometry lesson).

[2026-11-13 Europe/Brussels] - Modal dialog layout can retire its own scroll extent

**Context**: Encrypted profile controls needed wrapping recovery guidance and keyboard access at the supported minimum Terminal size.

**Symptom / Observation**: Three runtime assertions failed: focused commands were below the viewport despite successful focus events and an explicit content height. Actual TTY traversal reproduced the stationary viewport.

**Root Cause**: Public `ContentSizeChanged` event traces showed `Dialog.OnViewportChanged` calling `SetContentSize` during `ScrollVertical`, replacing the larger content extent with the viewport dimensions. Repeating focus tracking after layout could not preserve an extent owned by modal layout.

**Resolution**: Give an ordinary child `View` ownership of the scrolling content, its laid-out height and focus tracking. Keep the outer `Dialog` responsible for modal chrome. `dotnet build src/Configurator.Terminal/Configurator.Terminal.csproj -c Release --no-restore -v quiet` passed with zero warnings/errors; `dotnet test --project tests/Configurator.Terminal.Tests/Configurator.Terminal.Tests.csproj -c Release -- --treenode-filter "/*/*/*TerminalProfileWorkflowTests/*"` passed all 11 cases. Real English/Arabic TTYs at 120x40 and 80x24 reached Cancel and returned to the workbench.

**Why This Matters for Future Work**: A successful focus transition does not prove visibility. Assign scroll extent to a component whose layout contract permits it, and assert the focused control lies inside the actual viewport.

**References**:
- `src/Configurator.Terminal/Views/TerminalProfileDialog.cs:44`
- `src/Configurator.Terminal/Views/TerminalProfileDialog.cs:132`
- `tests/Configurator.Terminal.Tests/Profiles/TerminalProfileWorkflowTests.cs`
- `docs/internal/TERMINAL_CLIENT.md`

**Promotion Consideration**:
- [x] Stays in journal only (pinned modal layout behavior).

[2026-11-13 Europe/Brussels] - Independent WASM executables need independent runtime graphs

**Context**: The encrypted profile worker introduced a second SDK WebAssembly executable alongside the Browser app.

**Symptom / Observation**: Actual publication compiled both AOT runtimes but failed when the app merged duplicate runtime assets. A later ordinary-content import produced compatible duplicate routes even though the source files had different names.

**Root Cause**: An executable project reference admitted the worker runtime into the app's asset graph. After removing that reference, unqualified item metadata in the content import inherited an existing Content item's filename rather than each newly staged asset's filename.

**Resolution**: Publish the worker independently and import only its public output under `profile-worker/`. Qualify Link metadata with the staged source item name. The normal `dotnet msbuild eng/configurator/Configurator.Release.proj -nologo -verbosity:minimal -target:PublishConfiguratorBrowser` exited 0 with 22 worker and 69 app assemblies AOT compiled. Runtime custody and offline behavior remain separate checks.

**Why This Matters for Future Work**: Building each executable alone does not qualify their assembled static package. Inspect evaluated item identities and execute the actual publication owner; retain the separate capture and public-cache contracts.

**References**:
- `src/Configurator.Browser/Configurator.Browser.csproj:45`
- `src/Configurator.Browser/Configurator.Browser.csproj:60`
- `eng/configurator/Configurator.Release.proj:108`
- `docs/internal/PACKAGING.md`

**Promotion Consideration**:
- [x] Documented in the packaging owner; retain this diagnosis as evidence.

[2026-11-29 Europe/Brussels] — SukiUI Desktop tests share a UI dispatcher

**Context**: Desktop switched from Fluent to SukiUI while retaining Avalonia's real-control headless suite.

**Symptom / Observation**: Independent headless session threads produced cross-thread failures from SukiUI geometry. Popup tests also failed with `Unable to create IPopupImpl and no overlay layer is found for the target control`.

**Root Cause**: The pinned SukiUI build shares geometry across application instances. Its window template does not provide the popup overlay that the headless platform requests by default. These failures are distinct from the native X11 popup path.

**Resolution**: `DesktopHeadless` shares a `HeadlessUnitTestSession` with `PerTest` application isolation. The headless builder uses `OverlayPopups = false`; actual popup behavior is also checked in the Linux X11 NativeHost. The Desktop Release suite passed 489 tests, and both X11 source cohorts passed all 33 checks.

**Why This Matters for Future Work**: Keep application isolation distinct from UI thread affinity. Prefer supported platform configuration to private reflection or template changes. Inspect live pixels when offscreen captures disagree with native behavior.

**References**:
- `tests/Configurator.Desktop.Tests/DesktopHeadless.cs`
- `tests/Configurator.Desktop.Tests/DesktopApplicationTests.cs`
- `tests/Configurator.Desktop.NativeHost/README.md`

**Promotion Consideration**:
- [x] Stays in journal as pinned Desktop harness evidence.

[2026-11-29 Europe/Brussels] — Selected stage icon needs a live X11 check

**Context**: The Desktop cutover retained SukiUI’s side menu and verified stage selection against the existing workspace navigation model.

**Symptom / Observation**: On Linux x64/X11 the active Open icon was clipped at startup and disappeared after switching out and back. Selected Settings also lost its icon. The headless icon bounds check passed on the affected source.

**Root Cause**: The failure followed the pinned SukiUI side-menu item’s selected motion pose rather than the stage label, route or icon glyph. Disabling item motion in the active rail changed the live rendering without touching the menu template or selection command.

**Resolution**: Disable item motion only for Desktop stage rail items. Compare settled X11 framebuffer frames before and after Open → Settings → Open; both selected icons remained visible with the new setting. The Desktop Release suite passed 496/496 after the change.

**Why This Matters for Future Work**: Headless bounds can prove layout geometry without covering composition and motion. Confirm fast selection transitions and settled appearance separately on the real backend, and scope motion changes to the affected surface.

**References**:
- `src/Configurator.Desktop/Views/MainWindow.axaml`
- `tests/Configurator.Desktop.NativeHost/Program.cs`
- `docs/internal/PRESENTATION_STATE.md`

**Promotion Consideration**:
- [x] Keep with pinned Desktop harness findings.

### Native framebuffer evidence is separate from layout and control state

Headless checks correctly reported the active diagnostics pane, but the
X11 frame still highlighted the previous tab. A compositor render barrier
removed stale pane images; moving focus into the source editor then confirmed
that the incorrect highlight was not keyboard focus. A separate underline
bound to the active pane now paints selection independently of button chrome.

For native visual regressions, check geometry and state first, then capture the
rendered X11 window and inspect the relevant pixels. For contrast, sample the
painted outline against its adjacent surfaces; resolved brushes alone do not
prove what a theme paints. Keep keyboard, packaged execution, and independent
operator and assistive-technology evidence separate.

See `tests/Configurator.Desktop.NativeHost/README.md` for the capture procedure.

The Desktop Operator Workbench also found that the native client-size event
can arrive before the stage rail reaches its compact width. An immediate
measurement then reports too little room for the editor or document. Wait for
the measured rail state with a bounded deadline, then assert the original
visibility and minimum-height requirements. A resize event is not a layout
barrier, and a longer fixed delay cannot prove the rail ever settled.

[2026-11-30 Europe/Brussels] — Assert the admitted locale in bilingual UI tests

**Context**: Desktop tests supplied an Arabic parameter while exercising keyboard correction and compact shell layout against a synthetic definition.

**Symptom / Observation**: An Arabic blocker-count assertion rendered English. The old fixture admitted only English, so earlier Arabic-labelled passes had not exercised RTL.

**Root Cause**: Form locale selection accepts admitted definition locales. Setting the requested locale alone did not prove selection; the bilingual fixture also needed translation metadata and canonically ordered locale keys.

**Resolution**: Declare both locales and Arabic RTL in the fixture, and assert the selected locale before exercising the UI. Release Navigation passed 19/19, Layout 14/14, and eight paired English and Arabic F8 reruns passed without skips.

**Why This Matters for Future Work**: A parameter name is neither a locale assertion nor native direction evidence. Check admitted locale before the behavior under test; use native frames to confirm what the renderer actually displays.

**References**:
- `src/Configurator.Core/Definitions/DefinitionAdmission.cs`
- `tests/Configurator.Desktop.Tests/DesktopNavigationTests.cs`
- `tests/Configurator.Desktop.Tests/Views/MainWindowLayoutTests.cs`

**Promotion Consideration**:
- [x] Stays in journal only (Desktop fixture lesson)

---

[2026-11-30 Europe/Brussels] — Measure action contrast while the theme changes

**Context**: The Desktop Operator Workbench’s two native locale cohorts passed before visual inspection of the primary Review action.

**Symptom / Observation**: The first English X11 Light frame after switching from Dark showed dark glyphs on the previous dark button fill, at 1.40:1. The resting Light frame was readable.

**Root Cause**: The separately themed foreground and background did not reach the painted frame together. A guard that verifies resolved text and button geometry cannot see this mixed frame.

**Resolution**: The primary action now uses one high-contrast pair through the theme switch. Both full NativeHost `--minimum-expected-checks 33 --framebuffer-directory …` runs passed; English and Arabic Light and Dark specimens measured 10.70:1 for the painted label and fill.

**Why This Matters for Future Work**: Settled screenshots can pass while a reachable transition makes text unreadable. When foreground and fill can change independently, inspect both the first painted frame and the resting state.

**References**:
- `src/Configurator.Desktop/Views/WorkspaceActionBar.axaml`
- `src/Configurator.Desktop/Resources/DesktopStyles.axaml`
- `tests/Configurator.Desktop.NativeHost/README.md`

**Promotion Consideration**:
- [x] Stays in journal only (Desktop paint lesson)

---

[2026-12-03 Europe/Brussels] — A source-only edit can invalidate a valid release receipt

**Context**: Before splitting the Event revision-9 authoring source, we froze the Store package and its local delivery receipt.

**Symptom / Observation**: Adding one trailing LF to a scratch copy left the compiled definition byte-identical to `store/islamu-event/releases/9.json`. Checking it against the frozen receipt nevertheless returned `delivery-receipt-stale` (exit 1).

**Root Cause**: `DefinitionDelivery.cs` verifies two identities: canonical runtime bytes and exact authoring input bytes. Its `--check` compares the complete expected receipt, including `sourceSha256`. A source layout change can preserve the first identity without preserving the second.

**Resolution**: Kept the baseline untouched. Running `DefinitionDelivery.cs --write` to a separate destination for the reformatted input produced a receipt differing only in `sourceSha256`. The decision about recording project-closure provenance belongs to the project migration; ignoring the field would lose evidence.

**Why This Matters for Future Work**: Before promising byte-for-byte parity, name what must stay identical: release, authoring input, or both. Test the promise with the real delivery verifier, not just a comparison of canonical digests.

**References**:
- `eng/configurator/DefinitionDelivery.cs:150` (canonical comparison), `:158` (receipt check), `:203` (source hash)
- `store/islamu-event/releases/9.json`
- Source settlement `6f61d117df4c18b67786bfc2f41689c033ec2cc5`

**Promotion Consideration**:
- [x] Resolved by the software-release Store amendment: single-source receipts bind the exact file; project receipts additionally bind the captured source closure. A source change does not acquire release or target authority.

---

[2026-12-10 Europe/Brussels] — Embedded symbols can expose non-reproducible references

**Context**: The architecture-quality remediation compared locked Release NuGet packages built into two independent artifact directories.

**Symptom / Observation**: The schema generator package differed after its own generated paths and ZIP timestamps were normalized. Its two embedded PDBs contained the same Source Link JSON but had different debug IDs. The Core reference assemblies also had different hashes.

**Root Cause**: Core's generated assembly-info path still came from the physical scratch directory. The generator embedded reference identity in its own PDB, so normalizing the generator's paths alone could not remove that difference. Separately, setting `DebugType` late in `Directory.Build.targets` left NuGet looking for a sidecar and failing with `NU5026`.

**Resolution**: Set the Release symbol type early in each packable project and normalized external generated paths in the three tool compilations and their Core compile reference. Two locked `dotnet pack` runs per owner with `-c Release -p:ContinuousIntegrationBuild=true -p:RestoreLockedMode=true` and different `--artifacts-path` roots produced byte-identical packages. Inspecting the actual DLLs confirmed the embedded repository mapping.

**Why This Matters for Future Work**: For a package that differs despite an identical Source Link document, compare embedded debug metadata and compile references before changing the archive. A mapping to HEAD also does not establish that local edits can be retrieved at that commit.

**References**:
- `Directory.Build.targets`
- `eng/configurator/Configurator.DefinitionSchemaGenerator/Configurator.DefinitionSchemaGenerator.csproj`
- `docs/internal/releases/architecture-remediation-0.0.1.md`

**Promotion Consideration**:
- [x] Stays in journal as the diagnosis; the reproducibility recipe is in the release note.

---

[2026-12-11 Europe/Brussels] — One-pass Core iterators avoid ambient thread reads

**Context**: The validation session separated structural and omission traversal from async diagnostic delivery. Each scan has one consumer and is drained once.

**Symptom / Observation**: Locked Release compiled cleanly, but the Core assembly guard reported `System.Environment.get_CurrentManagedThreadId` calls in both generated scan types. The same guard failed when selected by itself.

**Root Cause**: The compiler-generated implementations for these `IEnumerable<T>` iterator blocks read the managed thread ID to decide whether to reuse the iterator as its enumerator. The reads are absent from authored source but present in the compiled Core assembly.

**Resolution**: Return owned `IEnumerator<T>` instances and explicitly dispose them at each call site. The rebuilt locked Release project passed with zero warnings and errors, and the unchanged compiled guard passed 1/1 when selected with `--treenode-filter '/*/*/CoreArchitectureTests/ProductAssemblyKeepsApprovedDependenciesAndBoundedCryptoAuthority'`.

**Why This Matters for Future Work**: For a one-pass Core traversal, reuse the repository's owned-enumerator pattern. Verify the compiled assembly guard as well as behavior; a source scan does not exercise this boundary.

**References**:
- `src/Configurator.Core/Definitions/DefinitionValidationSession.cs:122`
- `tests/Configurator.Core.Tests/Architecture/CoreArchitectureTests.cs:38`

**Promotion Consideration**:
- [ ] Candidate for a Core-specific rule after review.

---

[2026-12-13 Europe/Brussels] — Verify both identities on nested build events

**Context**: While separating capture observation from verification, a fixture ran a child MSBuild target and checked its output before replaying the recorded events.

**Symptom / Observation**: The successful child completion could be filed under its parent's event path. The original implementation accepted the altered record. See `tests/Configurator.Architecture.Tests/BuildCapture/BuildInputCaptureTests.SdkTasks.cs:288`.

**Root Cause**: Grouping by the target identity inside the event ignored the identity on the enclosing entry. Correct start and finish counts alone could conceal the substitution.

**Resolution**: Require the two identities to match before grouping by target, project and name. The authentic and substituted variants passed after the fix. Run `dotnet test --project tests/Configurator.Architecture.Tests -c Release --no-build --treenode-filter '/*/*/BuildInputCaptureTests/ChildCompletionMustRemainBoundToItsOwnTarget' --minimum-expected-tests 2` after building the capture tool and suite.

**Why This Matters for Future Work**: A verifier must bind independently recorded identifiers before it counts events. This regression covers the captured graph. A real Worker build still needs a complete, supported capture before it can have a seal.

**References**:
- `eng/configurator/Configurator.BuildCapture/Tasks/Verification/CapturedGraphVerifier.cs:134`
- `docs/internal/PACKAGING.md`

**Promotion Consideration**:
- [x] Stays in the journal. The verifier and regression own the rule.

---
