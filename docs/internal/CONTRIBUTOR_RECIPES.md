# Contributor recipes

> **Audience:** Contributors | AI agents
> **Kind:** Guide
> **Status:** Current source-grounded recipes with separately identified maintenance execution evidence
> **Owner:** Contributor Experience
> **Last Verified:** 2026-11-05
> **Source Anchors:** `PROJECTS.md`, `docs/internal/TESTING.md`, `eng/configurator/ValidateDefinitionDocumentation.cs`, `tests/Configurator.Core.Tests/Definitions/DefinitionSemanticTests.cs`, `tests/Configurator.Cli.Tests/Contracts/CliContractTests.cs`, `tests/Configurator.Browser.Tests/Interaction/BrowserEditingTests.cs`, `tests/Configurator.Artifacts.Tests/Publication/ProtectedArtifactBundleTests.cs`, `tests/Configurator.Desktop.Tests/Lifetime/DesktopPublicationLifetimeTests.cs`
> **Review basis:** Original proposed recipes inspected on 2026-10-30 and remain unexecuted; the maintenance section records only the separately executed 2026-11-05 checks and their limits

Choose the behavior you want to change, then follow its owner, example edit and
proportional check. These recipes show small, coherent contributions using
synthetic data. They are not requests to change working product behavior.
[Developer guide](DEVELOPER_GUIDE.md) explains the architecture;
[First contribution](FIRST_CONTRIBUTION.md) walks through a documentation change;
[Style guide](DOCUMENTATION_STYLE_GUIDE.md) explains how to write the result.

## Before using a recipe

Commands in the original worked recipes are **runnable current command forms,
source-inspected but not executed for these guides**. The separately dated
maintenance evidence below identifies actual executions. Run commands only as part of an authorized
contribution, from the repository root in a POSIX shell. Use SDK 10.0.404 from
[`global.json`](../../global.json), restored project dependencies and an existing
writable `"$HOME/.cache/agent-tmp"`. Product test projects are executable TUnit/MTP
owners. Their selectors below name inspected existing classes or methods, not
invented test names.

The build commands produce local Release outputs; test runs may create results
and temporary fixtures. Do not run while another owner is editing the same
slice. A repeat uses the current source and does not repair a failed invariant
by itself. Native filesystem cases additionally need the actual supported host.
Generated-output commands explicitly write their owning generated file; do not
run them for a test-only or prose-only change.

For domain, concurrency or privacy fixes, establish the runtime-failing invariant
before implementation. The example test additions here strengthen specified
behavior; they do not claim a known current defect or a demonstrated Red run.
If a test already covers the proposed case, do not duplicate it. Use
[Testing](TESTING.md#the-3-ring-progressive-verification-model) for wider phase
and workstream gates after the focused check, and [PROJECTS.md](../../PROJECTS.md)
for authoritative project scope.

| Task | Recipe |
| --- | --- |
| Explain an existing mechanism accurately | [Documentation](#documentation) |
| Guard a bounded definition assertion | [Core assertion](#core-assertion) |
| Guard the machine envelope | [CLI contract](#cli-contract) |
| Reject an obsolete editor callback | [Interactive editor](#interactive-editor) |
| Preserve installation facts through interruption | [Native cancellation and publication](#native-cancellation-and-publication) |

## Maintenance owner routes

This execution record is dated **2026-11-05**. It complements the proposed
recipes below; source inspection, controlled tests and actual host behavior
remain distinct kinds of evidence.

| Change | Owner and actual edit burden | Evidence and remaining limits |
| --- | --- | --- |
| Add a supported field, condition or translation | Public definition authoring. `tests/Conformance/synthetic-library.definition.json` adds lending-dependent `loanDays` and Arabic metadata. One definition, seven independently authored case rows, six existing consumers and their resource entries; no production exporter. | Six targeted owner builds and 62 conformance cases passed: Core 1, Presentation 1, CLI 19, Terminal 19, Desktop 21, Browser 1. These are owner API/entrypoint checks, not six packaged-host qualifications. |
| Change correction eligibility or validation guidance | Presentation's `DefinitionFieldValidation.cs` and owned resources derive shared facts. Desktop `FieldViewModel` and Terminal `TerminalFieldEditor` consume those facts. Change semantics once in their owner, then test affected adapters. | Shared correction facts and native adapter cohorts passed earlier in this workstream. A client caption or layout change still needs its rendered surface check. |
| Extend an existing output binding | The library definition repeats branch rows with item-scoped activation and output. Expected complete/draft bytes are literal independent cases in the conformance inventory. | The same 62-case cohort covers row scope, disabled rows, missing/type/choice refusals and noninvertible output. Unsupported binding vocabulary requires a Core contract change and generator checks. |
| Repair a lifecycle race | Desktop operation/publication owners separate physical settlement from owner notifications; Terminal workers consume captured inputs and adopt typed outcomes. Root branch/document/preparation races remain in Presentation. Direct async callers and owned tests migrated with the mechanism. | Actual stopped-owner Desktop settlement and native consumer-context regressions failed before repair; subsequent native chains passed Terminal 138 and Desktop 205 cases. Existing root fences already prevented some other tested resurrection cases; passing characterization is not proof of a former disclosure. Actual latency still needs separate measurement. |
| Qualify another admitted native host | The existing release target published CLI `linux-musl-x64`; no source, definition, editor, dependency or RID admission change was needed. An existing local Alpine image supplied required C++ and ICU libraries. | The exact standalone executable ran help, validation, protected creation and existing-file conflict on actual x64 musl in an isolated network-disabled container. Output matched the independent map case, mode 0600; conflict returned 74 and preserved bytes. This bounded maintenance exercise does not qualify every scenario, architecture, final candidate or assistive technology. |

The [independent corpus](../../tests/Conformance/README.md) explains the literal
case inventory and import limitations. [PROJECTS.md](../../PROJECTS.md#schema-and-dependency-probe-contracts)
routes generator and dependency work to its existing engineering owner.
Run only affected classes during implementation, then the required owner and
boundary checks at exit. Do not repeat settled suites to validate prose.

## Documentation

**Task and owner.** Clarify that a stale native save may leave an installation
receipt without restoring current readiness. Contributor Experience owns the
explanatory developer guide; Presentation and Artifacts/Security own the
underlying contracts. Start with
[Presentation's stale-save explanation](PRESENTATION_STATE.md#why-a-stale-save-can-still-have-an-installation-receipt)
and [protected artifacts](PROTECTED_ARTIFACTS.md), not a historical success count.

**Inspected source/test owners.**
[`ArtifactPublisherViewModel.SaveAsync`](../../src/Configurator.Desktop/ViewModels/Panels/ArtifactPublisherViewModel.cs)
captures bytes and clears preparation before awaiting native save. Its current
generation gates status publication.
[`DesktopPublicationOperation`](../../src/Configurator.Desktop/Operations/DesktopPublicationOperation.cs)
owns borrowed storage and settles the copied receipt before releasing its
operation. The existing
[`DesktopPublicationLifetimeTests.BorrowedSaveBytesSurviveInvalidationUntilConsumerSettles`](../../tests/Configurator.Desktop.Tests/Lifetime/DesktopPublicationLifetimeTests.cs)
covers cancel/edit/dispose orderings. Its test body retains bytes while held,
then asserts clearing and a settled receipt. Reading it is not a test pass.

**Smallest coherent edit.** In [Developer guide](DEVELOPER_GUIDE.md), improve the
native-save explanation only if it lacks this distinction. This is a
**conceptual replacement paragraph**, not a new contract:

> Editing the form retires the earlier save's eligibility to restore current
> output. It does not undo an installed file. Keep the established receipt
> separate from readiness, and retain borrowed bytes until the native consumer
> settles.

Keep the [policy link](DOCUMENTATION_ARCHITECTURE.md) and technical source route.
If changing operator instructions, update
[native output and recovery](../public/native-output.md) and its technical twin
under the parity protocol; a clarification in this contributor guide alone does
not change operator behavior.

**Focused command.** The prose owner is checked by
[`DocumentationCheck.Run`](../../eng/configurator/ValidateDefinitionDocumentation.cs),
whose arguments are `ROOT FILE...`:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet run --file eng/configurator/ValidateDefinitionDocumentation.cs -- \
  . docs/internal/DEVELOPER_GUIDE.md
```

No product test selector applies to a prose-only edit. The named Desktop test
above is the source evidence owner, not a suite to execute for wording.

**Expected evidence and limits.** Retain exit 0 and the actual
`DOC_CHECK files=1 ... errors=0` line, plus a manual check that the paragraph
agrees with the two contracts. The checker covers explicit local links,
supported anchors, fences and metadata. It does not prove save behavior or
request external links. Source inspection on 2026-10-30 established the cited
mechanisms and test assertions; neither the command nor the Desktop test ran
for this guide. Use [checker limitations](../../eng/knowledge/README.md#bounded-link-checking-and-honest-failures)
when interpreting a result.

## Core assertion

**Task and owner.** Guard the rule that string length counts Unicode scalar
values, not UTF-16 code units. Core owns validation; do not correct this in a
Browser or Desktop control. Start with the
[Core contract](CORE_DEFINITION_CONTRACT.md) and
[bounded conformance profile](DEFINITION_CONFORMANCE_PROFILE.md).

**Inspected source/test owners.**
[`DefinitionValidator.LocalValueValidAsync`](../../src/Configurator.Core/Definitions/Validation/DefinitionValidator.cs)
uses `EnumerateRunes().Count()` for `minLength`/`maxLength`.
[`DefinitionSemanticTests`](../../tests/Configurator.Core.Tests/Definitions/DefinitionSemanticTests.cs)
exercises validation/composition with real Core objects.
Its [`DefinitionFixture`](../../tests/Configurator.Core.Tests/Definitions/DefinitionAdmissionTests.cs)
supplies a required public `service.name` string, minimum length 1, and maximum
length 80. The
[`Core test project`](../../tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj)
references Core directly.

**Smallest coherent edit.** Add this **partial source example** as a method in
`DefinitionSemanticTests`, using that file's existing JSON and Core imports.
It changes only the in-memory fixture's maximum to 1; the JSON answer strings
below are synthetic. The existing fixture retains its identity and output
projection.

```csharp
[Test]
[Arguments("""{"service.name":"a"}""", true)]
[Arguments("""{"service.name":"\uD83D\uDE42"}""", true)]
[Arguments("""{"service.name":""}""", false)]
[Arguments("""{"service.name":"ab"}""", false)]
public async Task StringBoundsCountUnicodeScalars(string answers, bool ready)
{
    JsonNode source = JsonNode.Parse(DefinitionFixture.Json)!;
    source["configuration"]!["properties"]!["service.name"]!["maxLength"] = 1;
    Definition definition = DefinitionFixture.Parse(source.ToJsonString());
    DefinitionValidationResult result = DefinitionValidator.Validate(
        definition, DefinitionFixture.Answers(answers));
    await Assert.That(result.IsReady).IsEqualTo(ready);
}
```

The literal expected values derive from the bounded rule: the escaped surrogate
pair represents one scalar; `ab` represents two. Do not calculate the expected
answer by invoking the production length algorithm. If a real defect is exposed,
fix the shared validator and any affected admission/composition callers, then
update the public explanation and technical anchor together.

**Focused command.** Select the inspected existing class, which also includes
the proposed method after insertion:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Core.Tests/Configurator.Core.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/DefinitionSemanticTests/*" --minimum-expected-tests 1
```

**Expected evidence and limits.** Retain the build exit, test exit and actual
passed/failed/skipped counts. Confirm the four proposed cases were discovered;
the minimum guard prevents an entirely empty selection but does not prove all
four arguments ran. A regression Red run must fail for the assertion, not a
compile error. This is in-memory Core evidence, not client rendering, full JSON
Schema conformance or target acceptance. Source and fixture inspection were
completed on 2026-10-30; this excerpt was not compiled and no selector was run.

## CLI contract

**Task and owner.** Strengthen rejection of malformed machine-envelope version
identifiers without adding aliases. CLI owns serialization and its closed 0.0.1
machine contract. Start with [CLI contract](CLI_CONTRACT.md), not human-help
formatting or a private answer file.

**Inspected source/test owners.**
[`CliMachineOutput.Serialize`](../../src/Configurator.Cli/Rendering/Machine/CliMachineOutput.cs)
constructs a 0.0.1 envelope and newline-framed bytes.
[`CliCommandSchemaMetadata`](../../src/Configurator.Cli/Contracts/Schema/CliCommandSchemaMetadata.cs)
generates the schema.
[`CliContractTests.MachineContractRejectsUnsupportedEnvelopesAndCompilerHandshake`](../../tests/Configurator.Cli.Tests/Contracts/CliContractTests.cs)
changes a [synthetic envelope](../../tests/Configurator.Cli.Tests/Contracts/CliMachineFixture.cs)
and checks `machine-version`.
[`CliMachineContractVerifier`](../../tests/Configurator.Cli.Tests/Contracts/CliMachineContractVerifier.cs)
checks the response against independent rules for
[object shape](../../tests/Configurator.Cli.Tests/Contracts/CliMachineSchema.cs),
[diagnostics and detail pages](../../tests/Configurator.Cli.Tests/Contracts/CliMachineDetails.cs),
[values](../../tests/Configurator.Cli.Tests/Contracts/CliMachineValueRules.cs)
and [command vocabulary](../../tests/Configurator.Cli.Tests/Contracts/CliContractSpecification.cs).
[`CliMachineBoundaryTests`](../../tests/Configurator.Cli.Tests/Contracts/CliMachineBoundaryTests.cs)
also verifies actual CLI output through `CliFixture`, rather than only generated
schema metadata.

**Smallest coherent edit.** The version loop already covers trailing whitespace
and case changes. To check a leading space too, extend that loop and keep the
authoring and runtime handshake cases.

```csharp
foreach (string version in new[] {
    "islamu-configurator-command/unsupported",
    "islamu-configurator-command/v0.0.1 ", " islamu-configurator-command/v0.0.1",
    "ISLAMU-CONFIGURATOR-COMMAND/v0.0.1", "0.0.1", ""
})
    await Assert.That(CliMachineContractVerifier.Validate(
        CliMachineFixture.Mutate(
            root => root["schemaVersion"] = version)))
        .Contains("machine-version");
```

This is a test-only contract clarification; do not change the 0.0.1 emitter or
generated schema to admit the negative cases. For a separately approved shape
change, coordinate emitter/model, schema metadata, independent specification,
actual CLI boundary assertions, public CLI guide and technical contract.
Never update expected fields by deriving them from the emitter under test.

**Focused commands.** These existing classes cover the independent schema
contract and actual machine-output boundary:

The contract class checks malformed versions with independent verifier fixtures.
The separate boundary selector below checks actual CLI continuation admission
and its emitted receipt, not malformed-version rejection. Keep those evidence
claims separate; the test-only version-array edit does not change the emitter.

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/CliContractTests/*" --minimum-expected-tests 1
dotnet test --project tests/Configurator.Cli.Tests/Configurator.Cli.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/CliMachineBoundaryTests/FullInventoryOffsetsReachContinuationValidationRatherThanOldGrammarLimit" \
  --minimum-expected-tests 1
```

For a real schema-source change only, the inspected
[`generator entrypoint`](../../eng/configurator/Configurator.CommandSchemaGenerator/Program.cs)
owns regeneration and freshness:

```bash
dotnet run --project eng/configurator/Configurator.CommandSchemaGenerator/Configurator.CommandSchemaGenerator.csproj -- --write
dotnet run --project eng/configurator/Configurator.CommandSchemaGenerator/Configurator.CommandSchemaGenerator.csproj -- --check
dotnet run --file eng/knowledge/RenderCommandReference.cs -- --write
dotnet run --file eng/knowledge/RenderCommandReference.cs -- --check
```

`--write` replaces the one current generated schema at its unversioned path;
it is not part of the test-only example. `--check` is read-only with respect to
the schema and expects `configurator-command-schema-current`, exit 0.
The renderer projects that checked schema to the
[generated command reference](../public/cli-command-reference.md); it does not
generate semantic help. Follow [schema ownership](../../schemas/README.md) and
the [reference commands](../../eng/knowledge/README.md#generated-command-reference)
for projection self-tests and freshness.

**Expected evidence and limits.** Record each command's exit and test counts,
including the three offset cases selected by the named boundary method. Keep
the new malformed-version expectations and retained valid cases passing. A
generated-schema freshness pass alone does not prove actual CLI output.
The focused offset method is not publication or whole-CLI qualification.
All named owners/selectors were source-inspected on 2026-10-30; no command or
example edit was executed, and no new version acceptance is proposed.

## Interactive editor

**Task and owner.** Prove that a callback captured before an editor is unmounted
cannot edit a remounted field, while a fresh callback advances one revision.
Browser owns the callback's mounting lifetime; Presentation owns the answer
mutation and Core owns validity. Start with
[Browser ownership](BROWSER_UI.md) and [Presentation state](PRESENTATION_STATE.md).

**Inspected source/test owners.**
[`ConfigurationField.razor`](../../src/Configurator.Browser.Workspace/Components/Fields/ConfigurationField.razor)
captures form, path, input revision and action generation for callbacks.
[`ConfigurationField.razor.cs`](../../src/Configurator.Browser.Workspace/Components/Fields/ConfigurationField.razor.cs)
checks those facts in `IsCurrentAction` before `ChooseVariant` mutates state.
[`DefinitionFormModel`](../../src/Configurator.Presentation/Forms/DefinitionFormModel.cs)
owns the shared form.
[`BrowserEditingTests.RetiredVariantCallbackCannotEditAfterViewOnlyUnmountAndRemount`](../../tests/Configurator.Browser.Tests/Interaction/BrowserEditingTests.cs)
already holds a stale callback across collapse/expand. Its local `Form()` fixture
declares synthetic `first` and `second` variants.

**Smallest coherent edit.** Add revision assertions to that existing method.
This **partial source example** replaces its final stale/fresh invocation block,
after collapse/expand and the final `field.Render()`. All variables and the
admitted fixture come from that method:

```csharp
long revision = form.InputRevision;
await field.InvokeAsync(() => stale.InvokeAsync("1"));
await Assert.That(form.Snapshot().Values.ContainsKey("provider")).IsFalse();
await Assert.That(form.InputRevision).IsEqualTo(revision);
await field.InvokeAsync(() =>
    field.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("1"));
await Assert.That(form.Snapshot().Values["provider"].GetProperty("kind").GetString())
    .IsEqualTo("second");
await Assert.That(form.InputRevision).IsEqualTo(revision + 1);
```

Keep the fresh component lookup after rendering; do not keep a stale component
instance as the positive control. The ordinal `"1"` selects the second declared
variant, not a private answer interpreted as a label. If a failing regression
requires a fix, preserve the mounting/revision fence rather than adding a
second answer store or moving validation into the control.

**Focused commands.**

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/BrowserEditingTests/*" --minimum-expected-tests 1
```

The inspected
[`Browser test project`](../../tests/Configurator.Browser.Tests/Configurator.Browser.Tests.csproj)
references Browser and bUnit. Browser Release publication has additional
workload requirements; see [PROJECTS.md](../../PROJECTS.md) rather than treating
component tests as a published package check.

**Expected evidence and limits.** Record passing counts and demonstrate that
the stale action changes neither answers nor revision, while the fresh action
changes both as specified. No sleep or timing window is needed. A real UI fix
also needs the affected rendered keyboard/focus behavior on the actual surface,
with desktop/mobile checks as applicable. This bUnit example does not measure
latency, accessibility conformance, browser caches or physical devices.
Source/test inspection is dated 2026-10-30; the proposed assertions and commands
were not executed.

## Native cancellation and publication

**Task and owner.** Preserve the installed prefix when cancellation happens
after installation but before verification. Artifacts/Security owns those
physical facts; native adapters must retain them without reviving current
prepared output. Read [protected artifacts](PROTECTED_ARTIFACTS.md) and
[Presentation's stale-save explanation](PRESENTATION_STATE.md#why-a-stale-save-can-still-have-an-installation-receipt).

**Inspected source/test owners.**
[`ProtectedArtifactBundlePublisher.PublishAsync`](../../src/Configurator.Artifacts/Publication/ProtectedArtifactBundlePublisher.cs)
prepares every output before committing in order. It retains an established
result after exceptions, observes each outcome and clears cloned payloads in
`finally`.
[`ProtectedArtifactBundleTests.PostPublicationExceptionOrCancellationPreservesTheObservedPrefix`](../../tests/Configurator.Artifacts.Tests/Publication/ProtectedArtifactBundleTests.cs)
uses a real Linux writer with a deterministic post-installation fault seam.
Its `cancel` arguments cover exception and cancellation without a timing race.
[`ArtifactPublisherViewModel`](../../src/Configurator.Desktop/ViewModels/Panels/ArtifactPublisherViewModel.cs)
and [`DesktopPublicationOperation`](../../src/Configurator.Desktop/Operations/DesktopPublicationOperation.cs)
keep receipt/storage lifetime separate from current workspace eligibility.
[`DesktopPublicationLifetimeTests.BorrowedSaveBytesSurviveInvalidationUntilConsumerSettles`](../../tests/Configurator.Desktop.Tests/Lifetime/DesktopPublicationLifetimeTests.cs)
uses entered/release signals to hold the consumer through cancel/edit/dispose.

**Smallest coherent edit.** Strengthen the existing Artifacts test to assert
that its observed installed-but-unverified prefix is itself unsuccessful.
This **partial source example** belongs immediately after
`await Assert.That(observed.Single().Result!.VerificationSucceeded).IsFalse();`
in the named test:

```csharp
await Assert.That(observed.Single().Result!.Succeeded).IsFalse();
```

Keep its existing assertions: first file exists, second file does not,
installation is established, verification failed, the result matches the
observed prefix, cancellation has its own completion code, and bundle success
is false. This addition uses the existing synthetic artifact fixture and
`synthetic-inspection-fault` path; it introduces no destination or credential.
If the behavior fails, fix the writer/publisher fact retention, then the native
consumer if necessary. Do not translate cancellation into "nothing written."

**Focused commands.** The filesystem test explicitly requires Linux and a
filesystem supporting the protected writer. The Desktop selection is a
controlled headless lifetime test, not an actual X11 exercise:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet build tests/Configurator.Artifacts.Tests/Configurator.Artifacts.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Artifacts.Tests/Configurator.Artifacts.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/ProtectedArtifactBundleTests/PostPublicationExceptionOrCancellationPreservesTheObservedPrefix" \
  --minimum-expected-tests 1
dotnet build tests/Configurator.Desktop.Tests/Configurator.Desktop.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Desktop.Tests/Configurator.Desktop.Tests.csproj \
  --configuration Release --no-build \
  --treenode-filter "/*/*/DesktopPublicationLifetimeTests/BorrowedSaveBytesSurviveInvalidationUntilConsumerSettles" \
  --minimum-expected-tests 1
```

**Expected evidence and limits.** Record host/filesystem, exits and actual
counts: two Artifacts argument cases and three Desktop invalidation cases.
The first demonstrates established installation without successful verification;
the second demonstrates borrowed-byte lifetime, retirement of Save and settled
receipt retention. Neither proves whole-bundle rollback, other operating
systems, forced-termination cleanup or target acceptance.

Follow [native output recovery](../public/native-output.md) after real partial
publication: preserve the known prefix and unknown facts, inspect through
authorized local tools and use a fresh private destination rather than
overwriting a conflict. Test-owned temporary directories are cleaned by their
fixtures; that is not a production rollback promise. Source/test inspection on
2026-10-30 established these assertions, not an actual-host pass. No publication,
test, build or recovery command ran while writing this recipe.

## Record the result, not just the command

For any recipe, hand off the changed behavior, exact owner paths, synthetic
scenario, command exits and discovered/passed/failed/skipped counts. State
whether evidence is source-inspected, executed in-process, rendered or
actual-host. Include anything unrun and why. A proposed excerpt is not a shipped
fix, and a passing narrow selection is not a claim that every suite passed.

Use [AI review](../../AI_REVIEW.md) and the
[docs-impact contract](DOCUMENTATION_ARCHITECTURE.md#docs-impact-contract).
Keep unrelated shared edits and historical records intact. Submission and
publication follow [Contributing](../../CONTRIBUTING.md); these recipes grant
no Git, external-write or production authority.
