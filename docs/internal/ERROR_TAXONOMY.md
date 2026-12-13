# Error taxonomy

> **Audience:** Contributors | Maintainers
> **Kind:** Guide
> **Status:** Current checkout behavior and Core definition diagnostic policy
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-10
> **Source Anchors:** `src/Configurator.Core/Definitions/`, `src/Configurator.Core/Artifacts/`, `src/Configurator.Desktop/Platform/RemoteDefinitions/DefinitionRemoteFetcher.cs`, `src/Configurator.Presentation/Policies/EnvSchemaWorkspaceAdmission.cs`, `src/Configurator.Presentation/Workspace/`, `src/Configurator.Artifacts/Publication/ProtectedArtifactPreparation.cs`, `src/Configurator.Artifacts/Publication/ProtectedArtifactBundlePublisher.cs`, `src/Configurator.Cli/Hosting/CliApplication.cs`, `src/Configurator.Cli/Execution/Results/CliOutcomeLedger.cs`

Use the authority that made the decision to interpret a failure. A source
refusal means the input could not be admitted; a validation diagnostic describes
evaluation against an admitted definition; a protected-write refusal describes
a local effect. Cancellation is a lifetime decision, not a validation error.
An unexpected fault is not evidence that input was invalid or that no file
was created.

This guide is based on source inspection, not runtime or host qualification.
It defines no telemetry and grants no new provider authority. Configurator
prepares candidates; the target application still owns semantic acceptance,
authorization and apply.

## Core: admission, validation and preparation

| Carrier | What the producer reports | Logical location it can expose |
|---|---|---|
| `CompositionException` | One `CompositionFailureCode` shared by native readers and the bounded in-memory compiler. | Internal source coordinates only. |
| `AuthoringProjectException` | Refusal of the declared project graph, its inputs or merge. Caller cancellation propagates as `OperationCanceledException`. | Optional logical `DefinitionSourceSpan`. No physical path or original exception. |
| `DefinitionSchemaImportException` | A schema admission code and a read-only list of transformations observed before the refusal. | Bounded transformation coordinates. |
| `DefinitionException` | Expected rejection of malformed, unsupported, conflicting or over-budget data at a throwing Core boundary. Examples: `source-discriminator`, `definition-version`, `answer-contract`, `revision-conflict`. Its message is the code; it is not the underlying parser exception. | Optional known schema pointer, source span, line, column or byte offset. `WithLocation` may fall back to a known ancestor span or omit the schema location. |
| `DefinitionAuthoringDiagnostic` | Value-safe projection of a `DefinitionException`, e.g. `authoring-schema` from `DefinitionAuthoringCodec.TryParseJson`/`TryParseYaml`, or a lowering error projected by an authoring caller. Failed `TryParse` returns `false` and the diagnostic; it does not catch arbitrary exceptions. | Known public schema path, optional numeric document/span coordinates, line/column and byte offset. No source excerpt or filename. |
| `DefinitionDiagnostic` | Returned validation or composition fact, not a thrown exception. Examples: `value-required`, `value-invalid`, `constraint-failed`, `validation-limit` or `artifact-unknown`. A constraint warning is retained without itself blocking readiness; an error can block preparation. | Root field ID (or empty for no field), declared property segments, list indexes and map-entry ordinals. Typed corrections and declared constraint targets are bound to an input revision. A map-entry location identifies an ordinal, never the private key. |

`DefinitionValidationSession` converts its composition-budget and `path-limit`
failures into `validation-limit`. `DefinitionArtifactComposer` can project a
`DefinitionException.Code` into a returned diagnostic; it does not forward the
exception as part of the result. Import conflict results can narrow the
location to a declared schema container and return field identity and schema
metadata separately. A draft can defer missing secrets without establishing
complete readiness.

Expected admission failures may be translated at specific parsing and
lowering boundaries. That does not make `ArgumentException`,
`ObjectDisposedException`, or an unexpected execution fault a definition
rejection everywhere. Cooperative Core paths check the supplied token and
let cancellation unwind instead of minting an admission or validation code.
See the [Core contract](CORE_DEFINITION_CONTRACT.md#public-api).

## Presentation: intake and delivery authority

- **Remote definition intake:** `DefinitionRemoteFetcher.FetchAsync` returns
  `InvalidUri`, `BlockedHost`, `PayloadTooLarge`, `NetworkError`, `ParseError`
  or `Success`. URI and destination policy, the body bound and transport
  failures are intake decisions. Bounded bytes go through
  `DefinitionSourceCodec.ParseJson` or `ParseYaml`; a parse/admission refusal
  becomes `ParseError`, not a remote schema diagnostic. Expected transport
  failures and timeout become `NetworkError`; caller-token cancellation is
  rethrown. Unexpected faults outside the containment filters can escape.
  Failure variants contain no endpoint, response body or transport exception.
- **Local environment intake:** `EnvSchemaWorkspaceAdmission.Open` returns
  `Opened` or `Refused`. A refusal carries only Core admission codes or
  Presentation's own `local-opening-privacy`,
  `consumer-capability-unsupported` or `local-selection-retired`. A new
  selection retires the previous workspace even if the new one is refused.
  Cancellation at the admission checks throws; the local workspace's own
  `PrepareAsync` and `ExportAsync` can instead return `null` or `false` when
  authority is absent, cancelled or stale. A current preparation receipt can
  still report Core diagnostics; it identifies codes, admitted artifact IDs
  and bounded origin metadata, not answers or output bytes.
- **Shared workspace:** `PresentationWorkspace.ExecuteAsync` delivers a
  `PresentationOutcome` only for the current operation ID and generation with
  a live token. `OperationSettledMessage` carries session/workspace/operation
  identity, generation and status, not the result or its bytes. The workspace
  sends `Succeeded` for a committed delivery, not as a verdict on Core
  validation. Its cancellation and fault paths invalidate instead; do not
  infer that every member of `OperationStatus` is emitted here. Late or
  displaced results are discarded, and the workspace disposes owned output
  when it retires that output. Unexpected worker, observer or retirement
  failures can be rethrown to the in-process caller, including as an aggregate.
  That propagation is not a user-facing diagnostic or settlement payload.

See [Presentation state](PRESENTATION_STATE.md#why-a-stale-save-can-still-have-an-installation-receipt)
for why a stale workspace result and a historical save receipt are separate.

## Native artifacts: installation, verification and cleanup

`ProtectedArtifactWriter.PrepareAsync` stages or refuses a protected write;
staging does not install a file. The writer is available on Linux and
refuses unsupported hosts without an ordinary-file fallback. Statuses report
the decision at the writer boundary, not the validity of the answers:

| Status | Meaning |
|---|---|
| `InvalidRequest`, `UnsafeTarget`, `UnsupportedPlatform` | The request, destination or host did not pass protected-write admission. |
| `TargetExists`, `TargetChanged` before installation | A create-only conflict or destination change prevented this installation. |
| `PermissionDenied`, `IoFailure` | Access or I/O prevented the write at the reported step. |
| `Written` | Installation was established and immediate verification succeeded; cleanup can still fail. |
| `TargetChanged` after installation | Installation was established but immediate verification did not succeed. |

Check `ProtectedArtifactCommitResult.InstallationEstablished` before
interpreting `Status`. The Linux writer records installation when the create-only
link succeeds, before inspecting the destination. `VerificationSucceeded` is
an immediate observation, not an ongoing integrity guarantee. `CleanupFailed`
is independent of both facts. Neither an exception nor cancellation after
installation rolls back the file.

`ProtectedArtifactBundlePublisher.PublishAsync` prepares all destinations
before committing and retains ordered logical artifact IDs and recorded
commit results, including results established before a commit delegate throws.
`Completed` is not a guarantee of success; `Cancelled` and `ObserverFailed`
describe how the bundle stopped. `ObserverFailed` does not erase the result
recorded before notifying the observer. Unrecorded slots can remain null.
Unexpected faults outside the explicitly contained cases can propagate to the
caller. Publication receipts expose installation facts, not private destination
paths, staging names, bytes or exception details. See the
[protected bundle contract](PROTECTED_ARTIFACTS.md#bundle-preparation-and-publication).

## CLI: result and process contract

`CliApplication` projects command outcomes into the bounded human and machine
views. Exit meanings are command-specific within the categories below; Core
codes and native statuses are not themselves exit codes.

| Exit | Category | Typical decision |
|---|---|---|
| `0` | `success` | The requested local operation succeeded; target acceptance is still unassessed. |
| `2` / `3` | `validation` / `incomplete` | Known failed constraints or required changes; missing inputs or incomplete evaluation without known blockers. |
| `4` | `blocked` | Privacy, host, inverse or destination policy refusal, including eligible pre-install publication rejections on routes that opt in. |
| `64` / `65` | `usage` / `data` | Invalid invocation; malformed or inadmissible input, or a command-specific detail-reporting refusal. |
| `70` / `74` | `internal` / `io` | Unexpected fault; I/O, failed publication/cleanup or failed result delivery. |
| `130` | `cancelled` | Cooperative cancellation when an established failure does not take precedence. |

The generic exception mapping projects `DefinitionException` as
`definition-or-answer-invalid` at `/input`, `JsonException` as
`input-document-invalid` at `/input`, I/O and access exceptions as `io-failed`,
and unexpected exceptions as `internal-failed`. The definition command handler
can instead project the Core authoring code at `/source` with safe numeric
coordinates and an optional public schema span. The machine renderer bounds
codes and structural RFC 6901 pointers and projects typed correction
coordinates separately from source spans. `/input`, `/source` and `/output`
are logical roles, not filesystem paths. A bounded string is not automatically
safe; the producer must already have selected value-free metadata.

`CliOutcomeLedger` preserves established file facts independently of the exit.
An installed result with failed verification projects as `written` /
`established` / `failed` (write status / installation / verification). A
pre-install conflict is not `written`; `not-attempted` differs from `unknown`.
`unknown` is not evidence that nothing was written. Public stdout delivery is
not a native installation, and restricted answer-derived bytes are not sent
to stdout. Result-delivery failure returns `74` without a replacement envelope
or a rollback claim, even when output files already exist. See the
[CLI machine contract](CLI_CONTRACT.md#publication-and-machine-output) and
[exit reference](../public/cli.md#exit-codes--status-categories).

## Redaction boundary

Diagnostics, notifications and receipts may expose only the coordinates and
metadata their owner explicitly projects. Never include private answers,
passphrases, keys or generated secrets; private map keys or unknown input
member names; raw source excerpts, restricted artifact content or transport
bodies; physical input, output or staging paths; or raw exception messages,
inner exceptions, stacks or exception data. Use a known schema ancestor or
omit location when a more precise location is unsafe. Private result objects
and in-process exceptions may still exist at their owning call boundaries:
do not serialize or log them as a substitute for the safe projection.

## Core definition diagnostic catalogue

`DefinitionDiagnosticCodes` owns the stable strings authored by Core for
`DefinitionException`, `DefinitionDiagnostic` and `DefinitionAuthoringDiagnostic`.
Add new Core-authored codes there, then reference the named member at the emission
site. The architecture guard rejects unregistered constants and computed
strings it can resolve at the carrier and factory boundaries. Projections may
relay a code already chosen upstream; the catalogue does not validate arbitrary
runtime strings or take ownership of secret-validator codes. Other layers keep
their own outcome vocabulary.

Trace these paths when adding or verifying a Core definition diagnostic:

| Path | Current callable chain |
|---|---|
| Runtime and source admission | `DefinitionSourceCodec.ParseJson` / `ParseYaml` → `DefinitionProfile.CanonicalizeJson` / `CanonicalizeYaml` → `DefinitionCodec.ParseJson` / `ParseYaml` or the authoring path below. The runtime codec also admits directly through `DefinitionAdmission`. Include `AnswerSnapshotCodec.ParseJson` / `Serialize`, `AnswerSnapshot` construction, and `DefinitionPath.Parse` / `FromSegments` for private envelope and path exceptions. |
| Authoring and projections | `DefinitionAuthoringCodec.ParseJson` / `ParseYaml` → `DefinitionAuthoringCompiler.Compile` → lowering → `DefinitionCodec.AdmitCompiled`. Native `AuthoringProjectCompiler.CompileAsync` enters Core at `DefinitionAuthoringCompiler.Merge`. `DefinitionAuthoringCodec.TryParseJson` / `TryParseYaml` project through `DefinitionException.ToAuthoringDiagnostic` → `DefinitionAuthoringDiagnostic.FromException`; include direct calls to the projection. |
| Registry, fixtures and identity | `DefinitionRegistry` construction and `Resolve`; `DefinitionException.RegistryLimit` / `RevisionConflict`; `DefinitionFixtureDocument.ParseJson` / `ParseYaml` and `DefinitionFixtureRunner.Run`; `DefinitionAuthoringIdentityEditor.UpdateRevision` / `Fork`. |
| Evaluation | `DefinitionValidator.Validate` / `ValidateDraft` and internal supplied, import and cooperative validation (`ValidateSuppliedAsync`, `ValidateImportAsync`, `ValidateCooperativeAsync`) → `DefinitionValidationSession.RunAsync`. Include diagnostic callbacks as well as result lists. |
| Composition | `DefinitionArtifactComposer.Compose`; `DefinitionDraftArtifactComposer.Compose`, `ComposeBundle`, `ComposeActiveBundle`; `DefinitionBundleComposer.Compose` / `ComposeActive`; `DefinitionPreparationSession.PrepareAsync`, `PrepareActiveAsync`, `PrepareActiveDraftAsync`. Bundle and cooperative paths converge on `PreparePartsAsync`; per-artifact projection converges on `DefinitionArtifactComposer.ComposeValidatedAsync`. Include selection failures and caught exception-code projections. |
| Inverse import | `DefinitionImport.Inspect` / `InspectAsync` and `ReviewAsync` → `DefinitionValidator.ValidateImportAsync`; `DefinitionImport.Assess` → `MergeAsync` and `DefinitionImport.Conflict` → `ConflictDiagnostic` / `Failed`. Include copied diagnostics and locations narrowed during projection. |

Inspect transitive Core producers as well as public entry points. Other
families have their own carriers: for example `EnvSchemaReader.Import`
returns environment import outcomes, and `EnvSchemaLocalPreparation.Admit`
can relay `DefinitionException.Code` in a refusal. Inventory that relay at
its Core producer; do not turn all environment, Presentation, native or CLI
status vocabularies into aliases for the definition catalogue.
