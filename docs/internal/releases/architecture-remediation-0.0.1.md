# Architecture remediation notes for the 0.0.1 development baseline

> **Audience:** Maintainers | Contributors
> **Kind:** Development change notes
> **Status:** Work in progress; not release or publication evidence
> **Owner:** Packaging/Release
> **Last Verified:** 2026-12-10
> **Source Anchors:** `Directory.Build.props`, `Directory.Packages.props`, `src/Configurator.Browser/packages.lock.json`, `src/Configurator.Core/Definitions/DefinitionFieldId.cs`, `src/Configurator.Core/Definitions/DefinitionProfile.cs`, `src/Configurator.Core/Composition/`, `eng/configurator/GeneratePublicApiInventory.cs`

The package and product contract version remains `0.0.1`. These notes track
source changes for the unreleased baseline. They are not governed release
fragments, package provenance, or a request to publish.

## Breaking API changes

- `DefinitionProfile.FieldId(name)` now returns `DefinitionFieldId`, not `string`.
  Compare the typed identifiers when deriving metadata identity. Convert to its
  canonical string only at a string-facing boundary. `Parse` and `TryParse`
  accept already-derived identifiers; they do not prove definition membership.
  The existing wire values and schema property names are unchanged.
- The composition scale admission types (`CompositionScaleProfiles`,
  `CompositionScaleProfile`, `CompositionScaleProfileId`,
  `CompositionScaleAdmission`, `CompositionScaleAdmissionCode`,
  `CompositionScaleTelemetry`, and `CompositionScaleOutcome`) are internal to
  Core. These standalone development types were not used by client assemblies.
  Their visibility change does not add a telemetry provider.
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

## Browser dependency maintenance

The Browser's existing Blazor WebAssembly dependency now resolves at `10.0.16`.
The generated graph upgrades its transitive `Microsoft.Extensions.Validation`
to `10.0.16`, addressing `GHSA-rqwp-67g9-2w53` without suppressing NuGet Audit.
Locked solution restore and the Browser's direct and transitive NuGet audit
passed. The repository license policy accepted 155 package/version pairs,
including the updated Microsoft packages. These checks cover restored
dependencies, not the contents or behavior of a published payload.

For the discovery staging change, a separate local Release AOT package passed
five targeted package checks. The build registers discovery assets from a
generated inventory, not from all files present in staging. Repeated staging
keeps unchanged files and excludes retired entries from the package.
The discovery target also sealed and verified in isolation. Full Browser capture
remains unverified because native SDK task capture failed in the independent
worker. Neither result qualifies a hosted Browser session or a release.

## Local engineering packages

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
