# Architecture remediation notes for the 0.0.1 development baseline

> **Audience:** Maintainers | Contributors
> **Kind:** Development change notes
> **Status:** Work in progress; not release or publication evidence
> **Owner:** Packaging/Release
> **Last Verified:** 2026-12-12
> **Source Anchors:** `Directory.Build.props`, `Directory.Packages.props`, `src/Configurator.Browser/packages.lock.json`, `src/Configurator.Core/Definitions/DefinitionFieldId.cs`, `src/Configurator.Core/Definitions/DefinitionProfile.cs`, `src/Configurator.Core/Composition/`, `eng/configurator/GeneratePublicApiInventory.cs`

The package and product contract version remains `0.0.1`. These notes track
source changes for the unreleased baseline. They are not governed release
fragments, package provenance, or a request to publish.

## Breaking API changes

- Replace `DefinitionFormModel.ProfileActions` with `DefinitionProfileActions`.
  The default `ResolveNextActionableTarget` prioritizes errors. Call
  `ResolveNextErrorTarget` for errors alone and `ResolveNextRequiredTarget`
  for required fields first.
- The remote and Store result cases are now top-level types. For example,
  `DefinitionRemoteResult.Success` becomes `DefinitionRemoteSuccess` and
  `DefinitionStoreResult.ProjectNotFound` becomes `DefinitionStoreProjectNotFound`.
  Match env-schema outcomes on `EnvSchemaWorkspaceOpened` and
  `EnvSchemaWorkspaceRefused`. The Store model's `IconData` property replaces
  `IconDataUri`. The input member remains `iconDataUri`.
- Native protected output requires a Linux x64 or Arm64 process. Other
  process architectures report `UnsupportedPlatform` before path resolution.
  Windows and macOS continue to refuse protected writes.

- Catch `Configurator.Core.Definitions.Authoring.AuthoringProjectException`
  for project admission and native capture. It replaces the Artifacts
  `AuthoringProjectCaptureException` and carries the refusal code and optional
  logical source span. Cancelled reads throw `OperationCanceledException`
  with the caller's token. Composition failures share
  `Configurator.Core.Composition.CompositionException`.
- Use the executable and its generated command schema for CLI integration.
  CLI implementation types are internal. The schema and ratchet generators
  and the two test assemblies have explicit access to the implementation.
- Profile and keyring failure constructors reject undefined statuses and
  success values. Handle ordinary failures by their typed code.
  The shared `ExceptionPolicy.IsRecoverable` excludes runtime failures where
  cleanup and publication guarantees cannot be made.

- Read `ItemTitlePath` as a typed path on Core field metadata and Presentation
  editor projections. The wire name remains `itemTitlePointer`. Definitions
  that reach a public title through a protected container now fail admission.
  Remove the title hint or choose a genuinely public path.
- Read deployment `RecipePath`, `ScopePath` and scope `PrerequisitePaths`
  as `DefinitionPath` values. Core and Presentation sections and groups expose
  `Paths` in place of `Pointers`. Use `ToPointer()` for JSON Pointer text.
  Definition files retain their existing wire names.
- Pass `DefinitionSourceFormat.Yaml` for YAML to either Desktop byte loader.
  JSON is the default. The former Boolean format argument was removed.

- In import fixtures replace `expect.ready` with `expect.importReady` for
  autofill eligibility. Assert successful compatibility with
  `expect.importCompatibility`. Treating the success code as an expected
  refusal now fails the case.
- Use object initializers for `EnvSchemaPosition`, `EnvSchemaScaffoldIdentity`,
  `DefinitionFixtureCaseResult` and `SecretGenerationAssessment`. Read the
  computed fixture outcome and generation verdict from the result.
- Construct Presentation command, navigation, transfer, validation, theme,
  preparation metadata and secret operation records by property name. The
  same change applies to Browser launch, docking and offline state models.
  Worker messages must provide all five `ProfileWorkerAuthority` members,
  including the consent flag even when consent is false.
- The CLI machine projections now take named properties. Set the artifact
  ID explicitly and read coverage and readiness on the command result.
  Machine JSON field names and the command contract version are unchanged.
- `DefinitionProfile.FieldId(name)`, `FieldDefinition.Id`, `FieldState.Id` and
  `DefinitionImportSchemaLocation.FieldId` use `DefinitionFieldId`. Section
  field lists, import results and replaceable-default sets carry that type too.
  Pass a typed ID to `DefinitionValidationResult.FindField`. Use `TryParse`
  for external IDs and check membership against the current definition.
  Convert to text at the command or display boundary.
- `DefinitionImport.Conflict(definition, path)` accepts exact answer keys.
  The input revision argument is gone. An editor ID no longer acts as a
  substitute for a property name. Wire IDs and property names are unchanged.
- Initialize `DefinitionFormProgress`, `DefinitionFormSectionGroup`,
  `WorkspaceContextProjection`, `SectionStatusProjection` and
  `WorkspaceProgressSummary` by property name. These records now require
  each input, including both optional-field counts. For a section with no
  progress data, use `DefinitionFormProgress.Empty`. Read the properties
  directly in place of positional deconstruction.
- `catalogue describe --key` and `artifact import --revision-field` reject
  malformed IDs in the reserved `f-` namespace during option validation.
  Supply the exact `id` returned by `catalogue list`.
- `TryResolveCorrection` now returns editor IDs consistently for both
  field roots and descendants. Use `TryResolveCorrectionPath` when the caller
  needs an exact answer key. This keeps corrections unambiguous when one
  property name is another property's generated ID.
- The composition scale admission types (`CompositionScaleProfiles`,
  `CompositionScaleProfile`, `CompositionScaleProfileId`,
  `CompositionScaleAdmission`, `CompositionScaleAdmissionCode`,
  `CompositionScaleTelemetry`, and `CompositionScaleOutcome`) are internal to
  Core. These standalone development types were not used by client assemblies.
  Their visibility change does not add a telemetry provider.
- `DefinitionGuidanceLink.Url` and its constructor argument now use `Uri`.
  Render `OriginalString` to retain the authored spelling and fragment.
  Link equality still uses that exact text. Definition documents still use a
  string `url`, and the admission rules for public HTTPS guidance are unchanged.
- Protected-write callers now use `InstalledVerified()`,
  `InstalledUnverified()`, or `NotInstalled(status)`. Record a cleanup failure
  separately with `WithCleanupFailure()`. Cleanup does not erase the existing
  installation or verification facts.
- Desktop host integrations use `LoadDefinitionBytesNonInteractiveAsync` rather
  than the synchronous `LoadDefinition`. Await it to observe admission, and
  pass cancellation when the host can abandon the operation. Noninteractive
  loads still do not prompt for replacement.
- `BoundedFileInput.ReadAsync` accepts a `Func<ValueTask<Stream>>` for custom
  stream acquisition. An async picker supplies its pending open; a native
  synchronous opener returns a completed value from inside the delegate.
  Cancellation still waits for the physical open and disposal before rejecting
  the input. The path-based overload is unchanged.

`DefinitionArtifactFormat`, `DefinitionTargetUpdateMode`, and
`DefinitionRestartRequirement` now name their zero value `Uninitialized`.
No existing member was renumbered. A default value still has no wire token:
the vocabularies used by definition admission and schema generation exclude it,
and `ToToken` still rejects it.

The seven secret policy enums likewise name zero `Uninitialized`. Policy
validation still rejects an explicit zero, including when a caller sets an
optional enum to zero instead of leaving it absent. Published token strings
and existing numeric enum values are unchanged.

## Browser dependency maintenance

The Razor components, service registrations and embedded UI resources now
belong to `Configurator.Browser.Workspace`. Reference that assembly for
component tests. The `Configurator.Browser` executable retains WebAssembly
startup and static publication. The library uses the central
`Microsoft.AspNetCore.Components.Web` pin at the existing resolved version.

The Browser's existing Blazor WebAssembly dependency now resolves at `10.0.16`.
The generated graph upgrades its transitive `Microsoft.Extensions.Validation`
to `10.0.16`, addressing `GHSA-rqwp-67g9-2w53` without suppressing NuGet Audit.
Locked solution restore and the Browser's direct and transitive NuGet audit
passed. The repository license policy accepted 155 package/version pairs,
including the updated Microsoft packages. These checks cover restored
dependencies, not the contents or behavior of a published payload.

`BuildBrowser.cs` now owns discovery staging, ordinary Worker publication, and
the editor and profile asset operations. The Worker still publishes through
its own SDK graph. Discovery uses a generated inventory instead of including
every file in staging, and repeated staging keeps unchanged files and removes
retired entries.

The local Release AOT package passed all 16 live checks in each of Chromium,
Firefox and WebKit. All three standalone environment schema checks passed.
Regenerating the editor and profile assets reproduced the bundles and
original notices byte for byte. Only the two generator hashes changed in
the manifests. Both review clients now check certificate revocation and
refuse redirects.

The discovery and both asset verification targets sealed and verified in
isolation. The December 12 full Browser capture completed the Store and
ratchet generators within the existing time limit. Worker publication
reached SDK task hosts, JSON task factories and external tools for which
the capture owner cannot verify execution. It refused to seal the graph.
The published package has no complete provenance receipt.

## Code quality checks

Product compilation enforces the SDK complexity limit of 10. The architecture
suite measures methods, source files and types across partial declarations.
The [source limits](../GOVERNANCE.md) include a single capped exception for
the shared observable form. Terminal commands, editing, import, rendering and
retirement now have separate owners. The Browser editor delegates workspace
and publication operations while retaining the component identity for callbacks.

## Local engineering packages

The capture command and its MSBuild tasks are separate assemblies. Keep
`Configurator.BuildCapture.Tasks.dll` next to the executable assembly,
dependency manifest and runtime configuration when staging the trusted
capture tool. The CLI loads these tasks from the trusted tool directory.
The [packaging contract](../PACKAGING.md) describes the runtime boundary.

Single-file native publication excludes adjacent reference symbols when
`DebugType=none` is requested. This prevents ordinary developer PDBs from
appearing in a later release package. Publish to a fresh directory and run
the [standalone package checks](../PACKAGING.md#actual-cli-package-contract-validation).
The engineering packages below retain their own symbol policy.

The Release NuGet packages for AgentWorkflow, ReleaseEngineering, and
DefinitionSchemaGenerator embed portable debug symbols. For a reproducibility
check, run `dotnet pack` for the same project twice with
`--configuration Release -p:ContinuousIntegrationBuild=true
-p:RestoreLockedMode=true`; pass a different absolute scratch directory to
`--artifacts-path` each time. Keep the inputs and timestamp override, if any,
identical. Compare the resulting `.nupkg` files byte for byte.

The CI build maps the checkout through Source Link and gives generated files
under the external artifact directory a stable path. Archive entries default
to a fixed timestamp (`2024-01-01T00:00:00Z`), which is not the package's
release date. A Source Link mapping to HEAD is not proof that modified files
in a local checkout match the committed source. These settings apply to the
engineering tool packages only, not the native single-file or Browser payloads.

The [release runbook](../RELEASE_RUNBOOK.md) owns package evidence and
publication authority. Do not equate an owner build or API inventory with
release qualification.
