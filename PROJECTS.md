# PROJECTS.md - Project Boundaries & Verification Map

> **Audience:** Contributors | Developers | AI Agents
> **Status:** Authoritative
> **Primary Solution:** [`Configurator.slnx`](Configurator.slnx)
> **Source Anchors:** [`AGENTS.md`](AGENTS.md), [`AI_REVIEW.md`](AI_REVIEW.md), [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md), [`docs/internal/OPERATIONS.md`](docs/internal/OPERATIONS.md)

---

## 1. First-Use Project Map Workflow

`PROJECTS.md` is the authoritative map of verified solution structure, project responsibilities, protected paths, and targeted verification commands.

1. **Targeted Verification Default**: AI agents and developers must target verification against the specific affected project(s) by default. Broader solution-level builds are justified only by shared build settings, cross-project dependencies, solution wiring changes or workstream exit gates.
2. **Never Invent Placeholders**: Every project entry below corresponds to an actual `.csproj`. Never create or modify projects merely to satisfy a placeholder. Register only ready owners in the solution.
3. **No Secrets or Credentials**: Never record passwords, tokens, API keys or real connection strings in this document or any commit. Reproduction uses synthetic data or approved injected authorities.

---

## 2. Solution Structure & Project Roles

The [layer decision](docs/internal/adr/ADR-layered-client-boundaries.md) separates
11 product owners. All clients share Core semantics. Only interactive clients
use Presentation. Desktop and Browser Workspace opt into embedded discovery.
Core compiles ordered in-memory composition sources with aggregate semantic
limits. Artifacts owns Linux directory capture, descriptor-relative reads,
the native commit barrier and source recheck; this grants no target apply
authority. See the [native acquisition ADR](docs/internal/adr/ADR-native-directory-acquisition.md).
Browser reaches browser-safe Presentation and Core through Workspace, excludes native Artifacts,
and ships public static data. No sibling Event
checkout, backend contracts or running service may be a build input.

| Owner | Project directory |
| --- | --- |
| Bounded definition engine | `src/Configurator.Core` |
| Protected native writes | `src/Configurator.Artifacts` |
| Shared workspace and operation generations | `src/Configurator.Presentation` |
| Embedded catalogue generation, verified resource loading | `src/Configurator.Catalog.Embedded` |
| Machine CLI | `src/Configurator.Cli` |
| Terminal.Gui client | `src/Configurator.Terminal` |
| Avalonia Desktop client | `src/Configurator.Desktop` |
| Static Blazor WASM startup, public assets and publication | `src/Configurator.Browser` |
| Razor components, transient local workspace and browser services | `src/Configurator.Browser.Workspace` |
| Dedicated SDK WASM profile custody, Core only | `src/Configurator.Browser.Worker` |
| Optional container transport serving only published public files | `src/Configurator.Browser.Host` |

Corresponding focused suites live in `tests/Configurator.<owner>.Tests`.
`Configurator.slnx` registers the product owners and their suites, the
optional static host, architecture suite, engineering tools, schema generators
and dependency probes.
The static host has no product project references and processes no answers.
Its HTTP behavior is qualified through the actual container; the existing
Browser package suite continues to check the static publication independently.
The profile worker is an independently published SDK executable. Browser
references Workspace. Workspace references Core, Presentation and Catalog.Embedded.
Worker references only Core. Before
assigning content paths, ordinary Browser builds and publications publish Worker
to fresh intermediate staging and link only its public `wwwroot/` files beneath
`profile-worker/` as ordinary Browser Content. SDK compilation/AOT caches survive
under Browser's `obj/profile-worker-cache/`; stale staged files do not survive.
Captured builds use `BuildCaptureTask` for the child publication and retain its
separate restore/execution graphs and isolated intermediates. The main runtime
never references or packages the worker assembly in its own `_framework/`.
Shared wire records are linked first-party source. Focused Browser tests link the actual worker session
and codec, substituting only the external crypto/transport boundary; they do not
qualify SDK boot, WebCrypto, trimmed AOT, physical termination or memory erasure.
Run the authored host-channel boundary tests with the installed Node tool:
`node --test tests/Configurator.Browser.Tests/Profiles/ProfileWorkerHostTests.mjs`.
These execute the shipped host module with only the Worker and DOM boundaries
substituted; actual Browser requests, caches, responsiveness and SDK execution
remain separate qualification.

### Engineering & Dependency Owners

| Project Path | Role & Responsibilities |
|---|---|
| `eng/knowledge/Knowledge.cs` (file-based tool) | Classified tracked-knowledge inventory, original-content context profiles and current/audit link execution; native commands and limitations in `eng/knowledge/README.md`. |
| `.github/workflows/docs-quality.yml` | Read-only native documentation checks without the product matrix; optional manual history audit retains failure separately from current checks. |
| `eng/knowledge/RenderCommandReference.cs` (file-based tool) | Fixed public machine-schema metadata to generated CLI Markdown; `--self-test`, `--write`, `--check` and ordered generator verification in `eng/knowledge/README.md`. |
| `eng/configurator/ValidateDefinitionDocumentation.cs` (file-based tool) | Explicit Markdown links, supported heading anchors, fences and optional primary-document metadata; not a full Markdown renderer or semantic consistency proof. |
| `eng/agent-workflow/src/Configurator.AgentWorkflow/Configurator.AgentWorkflow.csproj` | Intent validation and repository-native workflow policy. |
| `eng/agent-workflow/tests/Configurator.AgentWorkflow.Tests/Configurator.AgentWorkflow.Tests.csproj` | Focused workflow/intent contract tests. |
| `eng/release/src/Configurator.ReleaseEngineering/Configurator.ReleaseEngineering.csproj` | Commit/change provenance, bounded release inputs, rendering and signed-evidence validation. |
| `eng/release/tests/Configurator.ReleaseEngineering.Tests/Configurator.ReleaseEngineering.Tests.csproj` | Generic release invariants using local inert fixtures, not Event publication authority. |
| `eng/configurator/Configurator.DefinitionSchemaGenerator/Configurator.DefinitionSchemaGenerator.csproj` | Definition schema generation and freshness checks. |
| `eng/configurator/Configurator.CommandSchemaGenerator/Configurator.CommandSchemaGenerator.csproj` | Generic machine command schema generation and freshness checks. |
| `eng/configurator/DefinitionDelivery.cs` (file-based tool) | Generic unsigned definition delivery verifier (`--source`, `--definition`, `--receipt`, `--source-url`, `--app-version`, `--entry`, `--locale`, `--write` / `--check`, `--self-test`). Checks exact canonical source/runtime agreement, declared selectors, and credential-free public HTTPS URLs while writing/checking deterministic unsigned receipts (`trustBoundary: "unsigned-local-verification-only"`). |
| `eng/configurator/Configurator.BrowserQualification/Configurator.BrowserQualification.csproj` | Published-browser Playwright (`Microsoft.Playwright` `1.65.1`, MIT, outside product closure) and Chromium CDP qualification runner. Executes `Q01–Q16` across real engines, emits detached `ValidateSupportQualification.cs` receipts (keeping human assistive-technology rows explicitly `unexecuted`), captures 46-sample `>= 36`-cohort `1x`/`4x` CDP timings for `MeasureInteractiveWork.cs` plus `QF01` preparation timings, and runs fail-closed `--self-test` negative controls in CI. |
| `eng/configurator/Configurator.BuildCapture/Configurator.BuildCapture.csproj` | Command-line host for evaluated-input capture, controlled checks, schema validation and receipt verification. Its Architecture regressions and actual graph checks establish capture evidence. |
| `eng/configurator/Configurator.BuildCapture/Tasks/Configurator.BuildCapture.Tasks.csproj` | MSBuild task activation and capture APIs for first-party generators. References the pinned SDK's MSBuild assemblies. No product runtime depends on the capture infrastructure. |
| `eng/configurator/BuildBrowser.cs` (file-based tool) | Browser discovery staging, independent worker publication, editor and profile asset verification. The `profile-worker` asset command owns exact one-component jose archive/lock/license admission and native generation of worker ESM assets, manifest and original MIT notice. It supports `--self-test`, `--review-closure directory output`, `--write root` and `--check root`; actual-host checks remain separate. |
| `eng/configurator/probes/communitytoolkit/Configurator.DependencyProbes.CommunityToolkit.csproj` | Approved MVVM dependency closure. |
| `eng/configurator/probes/dependency-injection/Configurator.DependencyProbes.DependencyInjection.csproj` | Approved DI dependency closure. |
| `eng/configurator/probes/yamldotnet/Configurator.DependencyProbes.YamlDotNet.csproj` | Approved YAML dependency closure. |
| `eng/configurator/probes/cryptography/Configurator.DependencyProbes.Cryptography.csproj` | Browser AOT qualification of bounded secret generation and cryptographic formats; probe evidence does not qualify the product payload. |

---

## 3. Test Projects & Coverage Targets

| Test Project | Boundary Under Test | Verification Scope |
|---|---|---|
| `tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj` | Definition admission, canonical identity, validation and composition | Fast in-memory invariants |
| `tests/Configurator.Artifacts.Tests/Configurator.Artifacts.Tests.csproj` | Restricted native writes, conflicts and unsupported-host rejection | Affected protected-write class/host |
| `tests/Configurator.Presentation.Tests/Configurator.Presentation.Tests.csproj` | Immutable workspaces and stale-result fencing | Affected shared-operation class |
| `tests/Configurator.Catalog.Embedded.Tests/Configurator.Catalog.Embedded.Tests.csproj` | Manifest resources, catalogue integrity and provider lifetime | Resource checks plus separate package membership |
| `tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj` | Command vocabulary, machine envelopes and artifact workflows | Affected CLI behavior |
| `tests/Configurator.Terminal.Tests/Configurator.Terminal.Tests.csproj` | Native terminal controls and transient input lifecycle | Affected headless/native surface |
| `tests/Configurator.Desktop.Tests/Configurator.Desktop.Tests.csproj` | Avalonia controls, selected state and protected-save workflow | Affected headless/native surface |
| `tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj` | Real classic Desktop lifetime, X11 controls, imports, protected writes and Event conformance | Separate executable; Linux x64/X11 only, named nonempty guards |
| `tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj` | Launch pinning, secret consent, transient custody, drafts, exports and offline policy | Affected bUnit/registry behavior; published-platform QA separately |
| `tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj` | Product boundaries, actual published packages and policy gates | Workstream packaging/closure exit |

Select tests by the changed behavior, not by the number of files. These scopes
are not promises of measured latency. No Event database, API or provider matrix
belongs to an offline Configurator verification run.

### Retained test and coverage evidence

`.ci/scripts/prepare-test-evidence.cs` owns bounded safe TRX/Cobertura
publication. Its native checks are:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet run .ci/scripts/prepare-test-evidence.cs -- --self-test
dotnet run .ci/scripts/validate-action-pins.cs -- .github/workflows
dotnet restore tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj --locked-mode
dotnet restore tests/Configurator.Presentation.Tests/Configurator.Presentation.Tests.csproj --locked-mode
dotnet run .ci/scripts/validate-dependency-license-policy.cs -- .
```

Self-tests prove the tool's synthetic safety/exit contract, not coverage.
The existing action-pin parser expects the workflow directory, not repository
root. The Core/Presentation test projects privately reference the centrally
pinned official MTP collector 18.9.0. Native restore promotes it to direct in
their locks and central-transitive in the other eight TUnit test locks
(Architecture, Artifacts, Browser, CLI, Desktop, Terminal, AgentWorkflow and
ReleaseEngineering). Versions and hashes stay unchanged. No collector dependency
enters a product project or package.

The build/test workflow retains unique owner/RID/source-run-attempt JSON reports
even on failure. Raw logs/TRX/coverage remain private. Only Core/Presentation
request coverage; other owners explicitly report `unmeasured`. The
[testing guide](docs/internal/TESTING.md#safe-retained-owner-reports) owns the
collection command, schema meanings and dependency provenance.

Initial Linux x64 Core and Presentation measurements are validated. The checked-in
`.ci/scripts/coverage.config` selects dynamic managed instrumentation so
Core's compiled image and its unchanged ambient-authority guard are preserved.
This workstation's initially empty dynamic report came from a missing profiler
ABI prerequisite, resolved using an already installed native library.
See the [measurements and prerequisite](docs/internal/TESTING.md#initial-collection-and-resolved-core-instrumentation-prerequisite).
Final workstream evidence must use settled source inputs; local measurements do
not prove remote uploads or other hosts.

---

## 4. Protected Paths (Explicit Task Authority Required)

The following paths represent sensitive boundaries or generated artifacts.
Modify them only when the developer's assigned task authorizes that scope;
existing task authorization does not require a second routine approval.

| Protected Path | Nature of Protection | Authorized Procedure |
|---|---|---|
| `schemas/`, `eng/configurator/generated/` | Generated schemas and contract ratchets | Fix the owning model/generator, regenerate natively and run its freshness check. Do not hand-edit the output. |
| `**/packages.lock.json` | Generated dependency closure | Change central versions/actual references, regenerate with native restore and verify the resolved closure. |
| `eng/configurator/dependency-notices/` | Reviewed supplemental notices for embedded dependency assets | Review exact package content and terms before updating a supplement; publish only with its matching restored package. |
| `.ci/**`, `.github/workflows/**`, `eng/release/**` | CI/release automation and provenance | Use assigned engineering scope, preserve read-only fork execution and fail-closed publication. No credential/trust transfer. |
| `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docs/internal/legal/**` | Licensing and third-party obligations | Preserve Steward MIT authority boundaries and every component's own terms/provenance. |
| `docs/internal/universal-configurator.md`, `docs/internal/go-to-market.md` | User-owned design/strategy documents | Preserve unmodified unless the user explicitly assigns their editing. |

---

## 5. Targeted Verification Commands

Run from this repository with SDK 10.0.404:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build eng/agent-workflow/src/Configurator.AgentWorkflow/Configurator.AgentWorkflow.csproj --configuration Release --verbosity quiet
dotnet run --project eng/agent-workflow/src/Configurator.AgentWorkflow/Configurator.AgentWorkflow.csproj --configuration Release -- validate-intents .agents/contract/intents.yaml
dotnet test --project eng/agent-workflow/tests/Configurator.AgentWorkflow.Tests/Configurator.AgentWorkflow.Tests.csproj --configuration Release
dotnet build eng/release/src/Configurator.ReleaseEngineering/Configurator.ReleaseEngineering.csproj --configuration Release --verbosity quiet
dotnet test --project eng/release/tests/Configurator.ReleaseEngineering.Tests/Configurator.ReleaseEngineering.Tests.csproj --configuration Release
```

For a product change, replace the project path with the affected owner, build in
Release, then run that owner's suite with MTP's `--project`. Do not run all
product suites for tooling-only changes. Protected-save, definition admission
and launch changes require invariant tests as well as their client surface.

Terminal.Gui uses the official NuGet package, an exact central version and
generated dependency locks. Packaging retains reviewed notices for its embedded
grammar/theme assets. No downstream archive, patch or upstream rebuild is owned
here. See `docs/internal/TERMINAL_GUI_DEPENDENCY.md` for the decision and history.

### Inner Loop - Fast Subtask Slicing

For the concrete affected in-memory class, use the MTP `--treenode-filter`
syntax shown in the [testing guide](docs/internal/TESTING.md#run-commands).
For example, after building the Core test project in Release with SDK 10.0.404:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet run --project tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj \
  --configuration Release --no-build -- \
  --treenode-filter "/*/*/DefinitionProfileConformanceTests/*" --minimum-expected-tests 1
```

This selects a concrete definition-conformance class, not every Core test.
Choose the class protecting the behavior you change; a requiredness change does
not justify running unrelated clients. Do not add sleeps, polling delays, database
containers or network I/O to an algorithmic inner-loop test.

### Phase Exit - Target Project Build & Test

Browser Release publication uses AOT and requires the `wasm-tools` workload
selected by `global.json`, plus Python 3 on Linux builders. See the
[Browser hosting guide](docs/public/browser.md) for setup. Debug remains
interpreted; the SDK performs AOT compilation during publication.
Browser builds also publish the independent profile worker in the selected
configuration, so a direct development build includes runnable worker assets.
Release builds therefore require the worker's AOT toolchain as well.
See [worker publication verification](docs/internal/PACKAGING.md#independent-profile-worker-publication)
for source-ready checks and the remaining actual-browser gates.

```bash
dotnet build src/Configurator.Core/Configurator.Core.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj --configuration Release --verbosity quiet -- --minimum-expected-tests 1
```

Use the actual affected owner from the tables above. Required security/privacy
invariants establish Red before the relevant fix; preserve unchanged passes and
run coherent source/caller/docs/regression slices continuously to phase exit.

### Plan Exit & PR Readiness

```bash
dotnet restore Configurator.slnx --locked-mode
dotnet build Configurator.slnx --configuration Release --verbosity quiet
dotnet format Configurator.slnx --verify-no-changes --verbosity quiet
```

Run relevant suites once at exit, with nonempty test-count guards. Pure prose
changes use link/anchor/format checks, not product builds. Tooling-only changes
use their native engineering owner; no unrelated product or Event suites.

## Standalone packaging

### Schema and dependency probe contracts

Both schema freshness owners ran successfully on 2026-11-05:

```bash
dotnet run --project eng/configurator/Configurator.DefinitionSchemaGenerator --configuration Release -- --check
dotnet run --project eng/configurator/Configurator.CommandSchemaGenerator --configuration Release -- --check
```

Definition generation accepts exact switches for schema write/check and example
write/check/family renewal; no arguments emit the runtime schema, invalid
arguments return 2, stale schemas return 1. Command generation requires exactly
one of `--write`, `--check`, `--stdout`; invalid arguments return 64 and stale
schemas return 1. Regenerate through these owners after an affected contract
change; never edit generated schema bytes to satisfy freshness.

The four probes under `eng/configurator/probes/` have narrower contracts than
product qualification. CI [runs both .NET dependency probes](docs/internal/OPERATIONS.md#run-the-mvvm-and-dependency-injection-probes)
after the locked Release build. CommunityToolkit executes a generated relay
command and checks the observable property and its change notification.
The DI probe resolves a transient service twice from one provider and checks
that the two instances differ.
YamlDotNet's executable checks one mapping document with a `root` key.
Cryptography exercises 37 bounded profiles and known vectors; its colocated
README requires actual AOT/browser execution and network observation.
Existing probe evidence does not qualify a changed product
payload. See the [maintenance routes](docs/internal/CONTRIBUTOR_RECIPES.md#maintenance-owner-routes)
for independently authored definition cases and actual execution limits.

Desktop native qualification runs separately from MTP/headless tests:

```bash
dotnet build tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj --configuration Release --verbosity quiet
dotnet run --project tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj --configuration Release --no-build -- --expected-rid linux-x64 --minimum-expected-checks 33
```

Its exact 33-name set preserves the original twenty-four guards, including
shared editing, typed maps/variants, import comparison and secret generation.
The generation scenario exercises rendered generation, validation correction,
reveal, explicit clipboard transfer and separate generated-password dismissal.
`D22-deployment-context-destinations` exercises the rendered atomic recipe/scope
selection and eligible destination refresh.
`D23-root-map-literal-controls` and `D24-root-variant-retirement` retain root
editing and retirement checks. D25-D30 cover appearance/contrast, guided root
correction, responsive text/focus, collection identity, metadata-only discovery
and selected-output review. D31–D33 cover profile library custody, profile
controls and focus, and protected profile output. Completion requires exact
name-set equality.
The count is the actual required name set,
not a claim that the current source has passed native qualification.
Parent-owned startup cohorts use
`CONFIGURATOR_NATIVE_UI_CULTURE=en` and `CONFIGURATOR_NATIVE_UI_CULTURE=ar`.
For settled X11 pixels, use `--framebuffer-directory` with a private display
as described in the [NativeHost README](tests/Configurator.Desktop.NativeHost/README.md).
Compare the exact guard inventory across both locales, not just the totals.
D01 checks that the active Open workspace card and its actions fit the native
viewport, and that Continue preserves the admitted workspace. D32 cancels
the managed X11 folder chooser without changing the selected directory, then
verifies recovery of the exact stored copy. Nonlocal folder selection is
covered at the storage-service boundary, not in the chooser.
Keep the NativeHost assembly identities separate from the private executable
digest and individual packaged smoke results; rebuilding either does not
refresh the other's receipt.
The scenarios reject missing/wrong native backend,
failed checks and incomplete counts. It does not qualify manual native dialogs,
assistive technology, a published payload or installers; those require separate
evidence. See [Desktop qualification](docs/internal/DESKTOP_CLIENT.md#native-qualification).

`eng/configurator/Configurator.Release.proj` owns `PublishConfigurator` and
`PublishConfiguratorBrowser`. Native outputs live under
`artifacts/configurator/<surface>/<rid>/`; static browser output is
`artifacts/configurator/browser/wwwroot/`. See the
[public packaging guide](docs/public/packaging.md) and
[technical anchor](docs/internal/PACKAGING.md) for commands and host limits.

`eng/configurator/package-desktop-arch.sh` freshly publishes and assembles a local
unsigned Desktop `.pkg.tar.zst` using native `makepkg`. It requires x86_64 Arch
and the documented build tools. Its focused native owner check is
`bash eng/configurator/test-desktop-arch-package.sh <older-archive> <newer-archive>`;
this uses real pacman in a read-only-host user namespace and checks install,
upgrade, removal, payload equivalence, operator-data preservation and installed
X11/Wayland-XWayland launches. It requires a Wayland session with XWayland,
`bubblewrap`, `strace` and `xorg-server-xvfb`. Run
`bash -n` on both scripts and `desktop-file-validate` on the desktop entry.
Broader unchanged product suites are not package assembly checks. X11 and
Wayland/XWayland installed launch evidence is separate from release qualification.

`tests/Configurator.Architecture.Tests` verifies compiled product boundaries,
evaluated release contracts and actual package closure. Publish all three Linux
x64 surfaces and Browser before running its complete current suite. The
Windows x64, macOS arm64 and Linux arm64 actual-host package and restricted-save
matrix is Planned; cross-publishing does not establish host behavior. A package
build is not evidence that every product or engineering suite passes; record
their actual commands and outcomes separately.

---

## 6. Verification Evidence Report Contract

Every task completion, milestone report or PR description MUST provide a
concrete **Verification Evidence Report**:

1. **Commands Executed & Exact Results**: State each command run, exit code,
   test counts (passed, failed, skipped) and execution duration.
2. **Checks Not Executed & Technical Justification**: Explicitly list relevant
   checks omitted and why; an engineering pass does not imply a product pass.
3. **Zero Fictitious Evidence**: Never state, imply or suggest that a build or
   test suite passed if the command was not actually executed in the session.

Pre-existing unrelated failures are findings, not an invitation to weaken tests
or repair another workstream. Reproduce/record the evidence proportionally,
quarantine it in task context and continue the assigned deliverable.
