# Testing

> **Audience:** Contributors | AI agents
> **Status:** Implemented testing policy
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-13
> **Source Anchors:** `PROJECTS.md`, `global.json`, `tests/`, `eng/release/tests/`, `.agents/rules/tests.md`

Selected reusable sections from Event revision
`c65788c36aaa4d2a7c0e4bbd7ccb0e96e529ae38` retain execution evidence, framework,
verification cadence, conventions and fixture responsibilities. Event historical
test counts and database/API/BFF infrastructure do not apply.

## Choose a current verification procedure

For cross-project moves verify the evaluated graph, emitted references,
friend grants, public type inventory and real packages independently. Use
`RoleDependencyTests` for forbidden symbols and `StandaloneArchitectureTests`
for assembly ownership. The source-size check limits files to 500 lines and
methods to 50. It counts each type's own lines across partial declarations,
with 300 for ordinary types and the existing 569 limit for the shared form
facade. Generated IANA data remains the sole generated table exclusion.

| Change or question | Start here |
|---|---|
| Prose, navigation or documentation metadata | [Documentation checks](../../eng/knowledge/README.md); no product build or suite |
| Executable definition examples | [Schema/example native owners](../../schemas/README.md), then affected behavioral fixtures |
| Core or shared-state behavior | [Progressive verification](#the-3-ring-progressive-verification-model) and [project commands](../../PROJECTS.md) |
| Rendered or native client behavior | [Test-layer selection](#choosing-the-right-test-layer), then the actual-surface gate |
| Test execution versus coverage | [Evidence distinctions](#test-execution-versus-measured-coverage) and [safe report collection](#safe-retained-owner-reports) |
| Published package or host claim | [Support index](STATUS.md) and [packaging contract](PACKAGING.md) |

The collection investigation and measured totals retained below are historical
evidence, not prerequisites for every test run. Follow the current commands for
the affected owner. Editorial changes cannot renew those measurements.

### Focused Architecture guard replay

The Architecture and ReleaseEngineering test projects build the local verifier
tools through [TestVerifierProfile.targets](../../eng/release/TestVerifierProfile.targets).
Each runner resolves the fixture from its own output directory. Rebuild the test
project after a tool changes. A previously staged local copy can otherwise
validate a different evidence contract. These synthetic checks confer no
signing or publication authority.

Use this procedure for a source-scanning Architecture guard with a retained
baseline. Run it from the assigned repository root. Read the owner commands in
[PROJECTS.md](../../PROJECTS.md), use the SDK pinned by the checkout, and record
HEAD and hashes of the relevant sources and policy files before building.

On the development workstation, use the cache directory for temporary output
and short test-runner IPC paths:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
export TESTINGPLATFORM_PIPE_DIRECTORY="$TMPDIR"
dotnet build tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj \
  -c Release -p:RestoreLockedMode=true -warnaserror
```

For guards that locate the repository by walking parent directories, run the
rebuilt assembly from its checkout-local output or copy its complete output
directory to a new checkout-local `.tmp/` stage. Do not mix dependencies from
another build. Set `assembly` to that test DLL's path, `guard_class` to the
selected test class, `expected` to the baseline case count, and `results` to a
fresh absolute receipt directory:

```bash
dotnet "$assembly" --treenode-filter "/*/*/$guard_class/*" \
  --minimum-expected-tests "$expected" --report-trx --results-directory "$results"
```

Compare the exact case names and count in the TRX, not just the runner exit
status. Require all selected cases to pass without skips, then recheck HEAD and
the recorded input hashes. Retain the command, outcome, and report location.
A canceled run without a complete report leaves the guard unverified. A
focused pass does not certify the full Architecture owner or recreate a frozen
baseline from different source inputs.

## Test execution versus measured coverage

Browser interaction performance uses published Release packages, not bUnit wall
clock assertions. The [qualification procedure](OPERATIONS.md#browser-interaction-qualification-2026-10-22)
binds trusted input, complete DOM state and final frames to exact candidate and
baseline inventories. Keep all 40 samples after five event-complete warmups,
first-use separately, with 1x/4x CPU, full search counts and actual viewport.
Unit tests guard custody, literal paths, correction read order, queued typing,
blur deduplication, remounting and paging. They do not prove latency, offline
platform behavior or assistive-technology conformance. A failed active budget
blocks qualification rather than becoming a weakened timing test.

The frozen indexed-edit package's 92 directional rows (3,680 measured samples)
pass those gates on the recorded reference host. Operations binds the exact
inventory, untouched comparisons, custody/layout evidence and quarantined
Desktop failures. This evidence does not certify preparation responsiveness,
screen-reader speech, physical mobile devices or actual browser UI zoom.

A passing TRX proves test execution, not line or branch coverage. A count of
passed cases and zero skips does not establish coverage unless those runs used
the collector and produced validated coverage files for the same commit.

Use unique report filenames so successive selections do not overwrite each
other. Inspect product assemblies and covered lines in the actual report before
interpreting percentages. No test count, local workflow validation or upload
implies that another analysis service received coverage. Missing measurements
must be reported as missing; test failures must not be converted into success by
publication. Configurator does not inherit Event's Codecov/provider publication
pipeline.

### Safe retained owner reports

`.ci/scripts/prepare-test-evidence.cs` accepts explicit `--owner`, `--test-runner-rid`,
`--run`, `--input`, `--output`, `--exit-code` and `--coverage required|none`
arguments. The input directory contains `results.trx` and, when required,
`coverage.cobertura.xml`. Each selection must use a fresh private directory.
The tool creates `<owner>-<actual-runner-rid>-<run>.json` without replacing an existing file.
CI run identifiers include the source SHA, workflow run, attempt and lane;
owner and host are separate filename components.

The JSON retains owner/test assembly identity, passed/failed/skipped counts,
duration, SHA-256 case identities, outcomes and fixed diagnostic codes. Test
names, parameter values, stdout/stderr, exception text, source paths, machine
names and TRX attachments are not copied. XML inputs are limited to 64 MiB each,
100,000 cases/classes and 1,000,000 class-line entries, with DTDs prohibited.
Coverage is computed from the selected product assembly's class-line entries
and branch numerators/denominators, not from supplied percentages or dependency
assemblies. Generated classes sharing a source line remain distinct, matching
the collector's class-line model. Raw files remain private and are not uploaded.

`EvidenceStatus: validated` means parsing succeeded, not that tests passed.
`CommandExitCode` retains the original process status. A nonzero test exit is
returned unchanged, including when report preparation fails. Invalid/missing
reports after a zero test exit return 1; they cannot turn into success or zero
coverage. Failed test counts survive an invalid coverage report.
`CoverageStatus: unmeasured` is explicit for runs without collection.
`--self-test` exercises synthetic positive/negative vectors and does not measure
product coverage. CI transports only checked safe JSON archives with `always()`
and seven-day retention, including failed selections; it does not upload the private command
log or overwrite dependency advisory files. The standalone loop continues
through owners and returns the first nonzero test/evidence status.

The selected collector is `Microsoft.Testing.Extensions.CodeCoverage` 18.9.0,
centrally pinned with `PrivateAssets="all"` only in Core/Presentation tests.
TUnit 1.63.0 already resolved this exact collector transitively. Native restore
promotes it to direct in those two locks and central-transitive in the other
nine TUnit test locks, without changing package versions or hashes. The exact
affected locks are in Core, Presentation, Architecture, Artifacts, Browser, CLI,
Desktop, Catalog.Embedded and Terminal tests, plus AgentWorkflow and ReleaseEngineering tests.
Its nuspec requires MTP >= 2.3.0; the actual closure
resolves MTP 2.3.3. The collector uses Microsoft .NET Library terms, not MIT:
development/testing use is permitted, while redistribution carries separate
requirements. Keep it out of product packages and preserve its original terms
and third-party notices if test tooling is ever conveyed. Central pinning does
not relicense it or authorize its redistribution.

Official interface sources, consulted 2026-10-27:
[MTP coverage](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-code-coverage),
[MTP TRX reporting](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-extensions-test-reports),
[collector configuration](https://github.com/microsoft/codecoverage/blob/main/docs/configuration.md)
and the restored 18.9.0 nuspec/license. Implementation uses documented interface
facts and independently designed allowlisted JSON output; no third-party
implementation is copied.

Collect a selected settled owner with native MTP arguments (no VSTest `--`
separator after `dotnet test` in this SDK):

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1
raw=$(mktemp -d "$TMPDIR/presentation-evidence-XXXXXXXX")
if dotnet test --project tests/Configurator.Presentation.Tests/Configurator.Presentation.Tests.csproj \
  --configuration Release --minimum-expected-tests 1 \
  --report-trx --report-trx-filename results.trx --results-directory "$raw" \
  --coverage --coverage-settings "$PWD/.ci/scripts/coverage.config" \
  --coverage-output-format cobertura --coverage-output coverage.cobertura.xml \
  > "$raw/command.log" 2>&1
then status=0; else status=$?; fi
dotnet run .ci/scripts/prepare-test-evidence.cs -- \
  --owner Configurator.Presentation --test-runner-rid linux-x64 --run local-presentation-unique \
  --input "$raw" --output artifacts/test-evidence --exit-code "$status" --coverage required
```

Choose a new run token for every invocation. Inspect the safe report and record
the source/build identity before interpreting it. Evidence preparation and
coverage enforcement run separately. Use the same coverage file to check
the owner's line and branch floors.

```bash
dotnet run .ci/scripts/prepare-test-evidence.cs -- \
  --check-coverage-floor Configurator.Presentation "$raw/coverage.cobertura.xml"
```

The [Core mutation job](../../.github/workflows/build-test.yml) runs the
[configured Stryker cohort](../../stryker-config.json) against definition
paths, registry identity and sensitivity policy. It fails below 80%. Review
survivors, uncovered mutations, runner errors and compile exclusions in
the JSON report. The score describes only this cohort.

### Payload-bound qualification versus owner tests

The [support receipt validator](PACKAGING.md#detached-support-qualification-receipts)
checks explicitly supplied source/build/payload identities, scenario relevance
and distinct passed, failed, verified-unsupported and unexecuted assertions.
Its focused `SupportQualificationTests` use synthetic receipts; their pass is
not a native-host, Browser, participant or AT qualification. Pre-package owner
reports stay payload-unbound. Exact-payload qualification requires the actual
frozen artifact and independently retained observation evidence.

#### Published-browser Playwright and CDP qualification harness

`eng/configurator/Configurator.BrowserQualification/Configurator.BrowserQualification.csproj`
pins `Microsoft.Playwright` (`1.65.1`, MIT) exclusively inside `eng/` (never in
`src/` or product packages, guarded mechanically by `StandaloneArchitectureTests`).
It serves three deterministic workflows:

1. **Fail-closed contract self-test (`--self-test`):** Runs in CI without browser
   binaries. Each control exercises a complete fixture or changes one fact,
   including a missing engine, contradictory host digest, synthetic engine
   version, incomplete timing cohort or reordered sample. Failure of any
   control returns a nonzero exit. These controls supply no support evidence.
2. **Multi-engine published-browser checks (`--base-url ... --engines chromium,firefox,webkit`):**
   Runs canonical checks `Q01–Q16` against a live static host or container using
   event-driven DOM/network waits (zero timing sleeps). The execution owner
   creates and disposes isolated contexts. Scenario methods receive those
   contexts. The receipt writer consumes their recorded observations only.
   A subset of engines supplies diagnostics. Only a passing run of all three
   engines can emit a `configurator-support-qualification-0.0.1` receipt.
   Human assistive technology, root-map and root-variant editing, and timed
   interactions stay `unexecuted` in this receipt. Typed scalar editing and
   scale discovery cannot establish those outcomes. The typed
   editing check opens the field help dialog, verifies the field path and
   collapsed technical details, closes the dialog and checks that the edits,
   selected option and omission survived. Mobile reflow checks the published
   workspace at 390 CSS pixels before testing keyboard focus, Arabic layout
   and narrow section navigation.
3. **Trusted-input Chromium CDP benchmarks (`--measure-interactive`):** Captures
   exact 46-sample (`1 first + 5 warmups + 40 measured`) cohorts across both
   directions and `1x`/`4x` CPU throttling (`Emulation.setCPUThrottlingRate`) for
   all 9 required core journeys plus extended compound-root/compact fixtures from
   `BuildInteractiveWorkFixtures.cs`, emitting `synthetic-interaction-0.0.1` JSON
   verified by `eng/configurator/MeasureInteractiveWork.cs` alongside `QF01`
   near-limit preparation timings (`<= 100ms` 1x / `<= 200ms` 4x).
   The runner and standalone measurement command share the parser in
   [InteractionEvidence.cs](../../eng/configurator/Configurator.BrowserQualification/Evidence/InteractionEvidence.cs).
   Missing directions, CPU rates or samples invalidate the input. A complete
   run that exceeds a budget returns 2 and preserves its observed outliers.

Use the HTTP or HTTPS origin of a healthy static host. Keep every output in
a new file outside the payload. Supply independently retained digests, the
source commit, the actual runner RID and a dirty-input SHA-256 digest. Use
the literal `null` only for a verified clean checkout. Each automated receipt
describes one browser host. Check the runner exit before validating the
receipt with the [packaged verifier](PACKAGING.md#detached-support-qualification-receipts).
Validation alone cannot authenticate a producer or establish hardware support.

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build eng/configurator/Configurator.BrowserQualification/Configurator.BrowserQualification.csproj --configuration Release --verbosity quiet
dotnet run --project eng/configurator/Configurator.BrowserQualification/Configurator.BrowserQualification.csproj --configuration Release --no-build -- --self-test
dotnet run --file eng/configurator/MeasureInteractiveWork.cs -- --self-test
```

For a live qualification, set the shell variables below from the independent
build, host and [fixture records](BROWSER_UI.md#public-collection-fixtures).
The full extended run measures 56 cohorts and eight QF01 fixture/rate pairs.
Omitting the fixture directory or using `--include-extended false` measures
the 36 core cohorts only and leaves QF01 unqualified.

```bash
set -euo pipefail
qual=eng/configurator/Configurator.BrowserQualification/Configurator.BrowserQualification.csproj
dotnet run --project "$qual" -c Release --no-build -- \
  --base-url "$CONFIGURATOR_HOST_URL" --engines chromium,firefox,webkit \
  --output "$report" --receipt-output "$receipt" --source-digest "$sourceDigest" \
  --build-digest "$buildDigest" --payload-digest "$payloadDigest" --host-digest "$hostDigest" \
  --commit "$sourceCommit" --dirty-digest "$dirtyDigest" --test-runner-rid "$runnerRid"
dotnet tests/Configurator.Architecture.Tests/bin/Release/net10.0/release-verifier/support/Configurator.SupportQualification.dll \
  --receipt "$receipt" --source "$sourceDigest" --build "$buildDigest" --payload "$payloadDigest"
dotnet run --project "$qual" -c Release --no-build -- --measure-interactive \
  --base-url "$CONFIGURATOR_HOST_URL" --fixtures-dir "$fixtures" --fixture-digest "$fixtureDigest" \
  --payload-digest "$payloadDigest" --host-digest "$hostDigest" \
  --interaction-output "$timings" --qf01-output "$preparation"
dotnet run --file eng/configurator/MeasureInteractiveWork.cs -- --input "$timings" \
  --fixture "$fixtureDigest" --payload "$payloadDigest" --host "$hostDigest"
```

### Local safe evidence archive

The native emitter owns `schemas/configurator-test-evidence.schema.json`.
Run `dotnet run .ci/scripts/prepare-test-evidence.cs -- --schema-write` to
regenerate it and `--schema-check` to reject drift. `--check-report FILE`
admits only canonical emitter JSON: unknown, duplicate or missing fields and
contradictory owner, assembly, count, outcome, coverage or diagnostic states
reject. These semantic checks supplement the generated structural schema.
File-based execution disables unused Native AOT compilation; it does not
suppress dependency audit findings.

`TestRunnerRid` is the actual .NET runtime identifier. Admission remains
`linux|osx|win` with `x64|arm64`; a different supplied
`--test-runner-rid` produces invalid evidence under the actual runtime identity
while preserving test counts and the original nonzero exit. Optional
`--package-rid` is a target drawn from the generated
`eng/configurator/generated/native-release-capabilities.json` admission.
For example, `linux-musl-x64` as a package target never claims musl execution
from a glibc runner. Owner reports may precede packaging and carry no payload
binding or qualification claim.

```bash
dotnet run .ci/scripts/prepare-test-evidence.cs -- \
  --archive artifacts/test-evidence --output artifacts/test-evidence-archive
dotnet run .ci/scripts/prepare-test-evidence.cs -- \
  --archive-check artifacts/test-evidence-archive
```

Archive creation admits 1-1000 safe reports, including failed/invalid selections,
with unique `(Owner, TestRunnerRid, Run)` identities. Each canonical report is
stored as `<index-sha256>/<report-sha256>.json`; `index.json` contains
`SchemaVersion: 1` and `Reports`, an ordinally sorted array of report SHA-256
digests. The directory name hashes the exact canonical index bytes. All writes
are create-only; the index is written last as the completion marker. A collision
rejects without replacing prior evidence. Partial writes remain for recovery.
Files are bounded to 64 MiB and each indexed set to 128 MiB of reports.
Raw TRX, logs, coverage, unexpected files and linked
input files/directories reject. The index contains no paths, values, aggregate
self-digest or package inventory.

Copy the entire archive root to another local location, then run
`--archive-check COPIED_ROOT`; no original reports or CI state are consulted.
The verifier rejects changed/missing/extra bytes, malformed indexes and report
contradictions. Preserve the printed `EVIDENCE_ARCHIVED <index-sha256>` identity
independently: local hashes establish integrity, not authenticated origin or
durable custody. The selftest exercises copied retrieval, tampering, missing
bytes, collisions, host mismatch and raw-data exclusion using synthetic inputs.

The workflow transports safe archives with `always()` and seven-day retention.
It also starts a bounded, cleaned-up localhost Host against an isolated copy of
the current Browser publication for Architecture HTTP policy tests. That run is
HTTP evidence, not container qualification. The release steward owns actual
archive custody; see the [release custody gate](RELEASE_RUNBOOK.md#safe-evidence-custody-gate).

### Initial collection and resolved Core instrumentation prerequisite

This subsection is a retained collection-investigation record. Its attempts,
failures and later correction explain the evidence; they are not a sequence to
repeat for a routine contribution.

On Linux x64 with SDK 10.0.302, the 2026-10-27 initial Presentation collection
executed 155 tests: 155 passed, 0 failed, 0 skipped, exit 0. Validated assembly
`Configurator.Presentation` measured 1,674/1,758 class-line entries and
1,201/1,368 branches. These are one run's measurements, not a maintained
threshold or a claim about other owners/hosts.

The initial Core collection executed 145 tests: 144 passed, 1 failed, 0 skipped,
exit 2. Its validated `Configurator.Core` report contains 3,188/3,783 class-line
entries and 2,737/3,683 branches, but this is **failed-run evidence**, not a green
Core baseline. Default collector instrumentation adds
`Microsoft.CodeCoverage.Instrumentation.Static.Tracker` types; the unchanged
`CoreArchitectureTests.ProductAssemblyRemainsBclAndApprovedYamlOnlyWithoutAmbientAuthority`
guard correctly rejects their ambient I/O and mutable statics. A dynamic-only
configuration passed all 145 tests but emitted an empty `<packages />` report;
the evidence tool rejected it with exit 1 rather than claiming coverage.

The repository's coverage settings now select dynamic managed instrumentation
with the same pinned collector. This leaves the compiled Core image unchanged;
no architecture assertion, test or covered product class is excluded. On this
rolling Linux workstation the profiler initially could not load because
`libInstrumentationEngine.so` requires the older `libxml2.so.2` ABI, while the
system provides `libxml2.so.16`. Native dependency inspection identified that
missing library. Pointing this local run's `LD_LIBRARY_PATH` at the already
installed Rider x64 debugger library directory satisfied it without installing,
copying or shipping a dependency. Other hosts must supply the profiler's actual
runtime prerequisites; an empty report still fails validation.

With that prerequisite available, the actual current Core collection passed
150/150 tests, zero failures/skips, exit 0. The safe report validated
`Configurator.Core`: 3,223/3,815 class-line entries and 2,745/3,687 branches;
TRX duration 903.5408 ms. The earlier failed static and empty dynamic attempts
remain historical failed evidence, not a green baseline. Final settled-source
Core/Presentation collection is still required after remaining product edits.
These local results do not prove GitHub execution or artifact delivery.

The same checked-in dynamic settings subsequently passed the current
Presentation 167/167 lane, zero failures/skips, exit 0. Its validated selected
assembly measured 1,699/1,771 class-line entries and 1,192/1,346 branches;
TRX duration 1,021.8177 ms. This successor supersedes the earlier 155-case
measurement for these shared-form/adoption inputs, without rewriting its history.

## Framework

The project uses TUnit through Microsoft.Testing.Platform (MTP), selected in
`global.json`. Browser semantic tests use bUnit. Use MTP's project selector, not
solution-level `dotnet test`.

| Feature | Usage |
|---------|-------|
| `[Test]` | Test method marker |
| `[Before(Test)]` / `[After(Test)]` | Per-test setup/teardown |
| `[Before(Class)]` / `[After(Class)]` | Per-class lifecycle hooks |
| `[NotInParallel]` | Serialize tests sharing resources |
| `Assert.That(x).IsEqualTo(y)` | Fluent async assertions |
| `Assert.Multiple()` | Group multiple assertions |
| `[Explicit]` | Intentionally selected real-renderer/rehearsal checks |

## The 3-Ring Progressive Verification Model

Keep verification bounded to actual owners. For the universal MVP workstream,
security invariant-breaker Red runs once before the relevant fix. Otherwise
complete coherent source/caller/docs/regression slices continuously, then run
one targeted Release build and affected classes at phase exit. Preserve passes;
rerun only failed or newly affected checks. Broader checks run once at final
workstream exit.

| Ring | Scope & Cadence | Permitted Suites & Infrastructure | Purpose |
|---|---|---|---|
| Inner loop | Relevant invariant-breaker Red or newly discovered concern | Focused in-memory owner tests; no containers/network | Prove the failure and local invariant |
| Phase exit | Coherent phase completed | Targeted Release build and affected classes | Project-level integrity without unrelated suite delays |
| Workstream exit | Before final handoff/PR | Required affected-owner suites and relevant architecture/package checks once | Cross-owner and package drift |

### Fast-Loop In-Memory Slicing vs Native Integration Testing

Pure algorithmic, normalization, validation and state-machine invariants belong
in Core or Presentation tests. Do not launch clients or exercise filesystem
output just to prove pure in-memory behavior. Native Artifacts tests exercise
real protected create-only output; client tests exercise the actual adapter
seam. Architecture/package checks verify evaluated project contracts and actual
closure. None requires an Event database or running service.

Windows/macOS protected save and Linux arm64 package behavior remain
**Planned** until Artifacts and package/flow checks execute on those actual
hosts. A Linux x64 test or cross-publish does not satisfy their host gate.

### The Yak-Shaving Quarantine Rule

When working on a feature or bug fix:

1. Do not repair pre-existing unrelated suite rot or fixture failures.
2. Establish whether the failure also occurs on untouched baseline evidence;
   do not create branches/worktrees when the task forbids them.
3. Record proven pre-existing failures in task-owned `*-context.md` under
   `Validation Baseline / Pre-Existing Technical Debt` (or `dev/backlog/`),
   quarantine them and proceed with assigned scope. Label unproven origin as
   unverified, not pre-existing.

## Test Projects

| Behavior | Project |
|---|---|
| Definition admission/evaluation | `tests/Configurator.Core.Tests` |
| Protected native writes | `tests/Configurator.Artifacts.Tests` |
| Immutable workspace/generation fencing | `tests/Configurator.Presentation.Tests` |
| Catalogue resources, canonical reads and disposal | `tests/Configurator.Catalog.Embedded.Tests` |
| Machine CLI | `tests/Configurator.Cli.Tests` |
| Terminal interaction | `tests/Configurator.Terminal.Tests` |
| Desktop interaction | `tests/Configurator.Desktop.Tests` |
| Browser semantics | `tests/Configurator.Browser.Tests` |
| Compiler role and readability diagnostics | `tests/Configurator.CodeStyle.Analyzers.Tests` |
| Compiled boundaries and package closure | `tests/Configurator.Architecture.Tests` |
| Read-only agent guard | `eng/agent-workflow/tests/Configurator.AgentWorkflow.Tests` |
| Release policy and local Git evidence | `eng/release/tests/Configurator.ReleaseEngineering.Tests` |

### Run Commands

Run from Configurator with SDK 10.0.404. Replace the Core paths below with the
affected owner; do not run all product suites for engineering-tool changes.

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/<TestClass>/*" --minimum-expected-tests 1
```

`<TestClass>` is a selector placeholder, not a literal runnable test name. Confirm
the actual class/method and retain passing counts. Use the commands in
[PROJECTS.md](../../PROJECTS.md) for owner and packaging gates.
Full current architecture execution requires the three native Linux x64 surface
packages and static Browser output first; a package build alone is not evidence
that every suite passes.

### Disabled Test Governance

Never delete, skip or weaken an existing failing test to make a change green.
Required but unimplemented future behavior belongs in an explicit tracked
obligation, not a claimed passing test. Existing intentional exclusions need a
documented category, removal condition and owner; they remain unexecuted evidence,
not completed acceptance. Do not comment out `[Test]` to hide a failure.

Use `[Explicit]` for valid, intentionally opt-in runtime or release-rehearsal
tests whose infrastructure/duration makes them unsuitable for an unfiltered
developer run. Keep a positive filter documented so evidence remains runnable.
The tool-bundle environment variable alone does not select explicit tests.

Skip reason requirements:

- `Category:` names the owning suite/lane.
- `Removal:` states the concrete condition for re-enabling or deleting the skip.
- No permanent skips; infrastructure-gated tests need a documented selected lane.
- No preservation tests for obsolete endpoints, shapes or behavior in greenfield
  development. Delete obsolete tests, never required failing tests.

Do not claim an Event source-hygiene gate exists in Configurator merely because
these conventions were transferred.

## Architecture Tests

### Executable Architecture Contracts

Architecture tests enforce rules through compiled assembly/type relationships,
reflection, runtime behavior or parsed machine-consumed schemas and evaluated
project contracts. They must not freeze raw C#, Razor, CSS, Markdown prose,
class-name inventories, line counts or historical debt allowlists.

Structured manifests are appropriate only when shipped machine-consumed
contracts or generator inputs, with the complete current surface derived
independently. A stale historical exemption is not a contract. When no executable
seam can prove a style preference, use an analyzer or review guidance, not a
source-text test.

Product tests never consume `AGENTS.md`, `.agents/**`, Markdown under `docs/`,
active plans/tasks/evidence, journals or skill prose. Validate machine-readable
automation artifacts through the consuming parser or an explicit `eng/` tool.
Invoke documentation generators directly, not as disguised TUnit tests.

Browser component tests use generic bUnit rendering and typed parameter builders
for compile-time-known public components. Reserve `DynamicComponent` for behavior
that genuinely selects a descriptor at runtime. Invoke load/toggle/save actions
through rendered controls rather than reflective calls into private behavior.

`Configurator.Architecture.Tests` verifies compiled product boundaries, evaluated
release contracts and actual package closure. Event's assurance-audit executable
is not a Configurator command. Package prerequisites remain in `PROJECTS.md`.

## TDD Workflow

### Native Desktop qualification

`tests/Configurator.Desktop.NativeHost` is an isolated executable, not an MTP
project. It initializes the real Desktop App and classic lifetime on the main
thread and requires Linux x64/X11. Thirty required named scenarios exercise actual
controls, JSON/YAML/dotenv import, preparation, native owner-only/create-only
saves, bundle preflight/recovery, stale import, close and one/two/three-tenant
Event manifests with independent expected fields. Missing display, wrong
backend/RID, timeout, failure and incomplete counts reject the run.

The required set preserves the original twenty-four names, including
`D20-read-only-import-comparison`, `D21-secret-generation-validation`,
deployment selection and root map/variant guards. D25-D30 add appearance
precedence/contrast, guided root correction, responsive 200% text/focus,
collection paging identity, private metadata discovery and unified output
review/save. Require exact thirty-name equality in each en/ar startup cohort.
Capture sidecars record actual viewport, font roles, render scale, locale,
appearance and loaded first-party payload SHA-256/MVID identities.
The secret scenario exercises shared generation and validation through actual
Desktop controls. Its inclusion is a required check, not a claim that the new
candidate passed native or published-package qualification. Comparison tests use real form/publisher
behavior and controlled external acquisition and owner-thread gates. They check
read-only answers/drafts/preparation, schema-only explanations, deliberate
adoption refusal and stale completion separately from physical read cleanup.
Use the focused Desktop filter
`/*/*/(DesktopImportComparisonTests)|(DesktopShellViewModelTests)|(DesktopApplicationTests)/*`
with `--minimum-expected-tests 1` after building that owner. Headless execution
is not actual native/published comparison evidence. Published interaction,
resource/latency measurements, manual dialogs, keyboard, RTL/scaling and
assistive-technology requirements remain separate qualification work.

Run its commands from [PROJECTS](../../PROJECTS.md#standalone-packaging).
Headless checks remain faster invariant/focus evidence. Neither harness replaces
actual published binary, installed-package, physical keyboard or assistive
technology verification. A dispatcher-flushed native import case guards against
deferred TextChanged initialization invalidating imported form state.

TDD is the default unless explicitly allowed to skip:

1. Write a failing test defining expected behavior.
2. Run to confirm it fails for the right reason.
3. Write minimal code, just enough to pass.
4. Run the relevant tests; all must pass.
5. Refactor with tests green.

The approved phase cadence above controls execution timing. Pure-prose changes
need documentation checks, not new tests that pin wording.

## Test Conventions

### Do

- Test one behavior per method.
- Use descriptive names: `MethodName_Condition_ExpectedResult`.
- Use real data and APIs in integration tests; avoid mocks in end-to-end flows.
- Run required project-level suites before a PR, never solution-level tests.
- Keep output pristine: no unexpected warnings or stack traces.
- Prefer deleting unnecessary compatibility-only tests over obsolete behavior.
- Derive expected results independently of the implementation under test.
- For async behavior, subscribe to the exact signal before triggering work and
  await it with a bounded timeout.

### Do Not

- Delete or weaken failing tests to make a suite pass.
- Commit with broken affected tests.
- Mock away an in-process integration seam that the test is intended to assert.
- Create ad-hoc test scripts; use the test projects.
- Skip required architecture/package evidence.
- Comment out `[Test]` attributes to hide failure.
- Add compatibility tests for obsolete behavior in greenfield development.
- Use timing sleeps, source/CSS scraping or internal mock-mirroring assertions.

## Test Data And Fixtures

- **Core tests:** construct admitted definitions and invalid boundary inputs.
- **Presentation tests:** use immutable state and explicit operation signals;
  assert stale-generation rejection through observable behavior.
- **Artifacts tests:** use isolated temporary output directories and real native
  protection; preserve sensitivity floors and create-only failure semantics.
- **Client tests:** exercise adapter semantics; Browser keeps answers transient,
  requires workspace consent for secret leaves and excludes answers/output from
  public caches/requests. Unit seams do not replace published-browser network,
  cache/update, accessibility and export evidence.
- **Release tests:** disposable Git repositories and synthetic trust fixtures
  prove local validation only. Real-renderer checks run sequentially because
  independent processes share the synthetic promotion-root output.

### Choosing the Right Test Layer

| Question | If Yes | If No |
|---|---|---|
| Does behavior require real browser JS or visual interaction? | Focused browser QA plus semantic seams below | Next question |
| Does it exercise native output protection? | Artifacts tests | Next question |
| Does it exercise client rendering or accessibility? | Corresponding client suite | Next question |
| Does it exercise shared state/generation behavior? | Presentation tests | Next question |
| Does it verify definition admission/evaluation? | Core tests | Reconsider whether a test is needed |

## CI Pipeline Integration

Locked restore requires matching generated `packages.lock.json` updates when
package inputs change. Restore, Release build, per-project execution and retained
reports are separate evidence. Do not imply source-derived tests that require
absent Event CI scripts are runnable publication gates here; the workflow owner
must rebase them first. Real renderer fixtures do not activate signers or provider
publication.

## Related

- [Project commands](../../PROJECTS.md)
- [Operations](OPERATIONS.md)
- [Release renderer selectors](../../eng/release/README.md#tests)
- [Protected artifacts](PROTECTED_ARTIFACTS.md)
