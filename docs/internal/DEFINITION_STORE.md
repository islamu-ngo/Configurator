# Definition store engineering contract

> **Audience:** Maintainers and contributors
> **Owner:** Core
> **Contributing reviewers:** Native store tooling, Presentation, embedded catalogue, Desktop and Browser discovery
> **Source Anchors:** `eng/configurator/BuildDefinitionStore.cs`, `src/Configurator.Presentation/Catalog/`, `src/Configurator.Catalog.Embedded/`, `store/`, `schemas/definition-store-curation.schema.json`
> **Status:** Desktop and Browser bundle the offline catalogue. The catalogue grants no publisher authentication or host authority.
> **Last Verified:** 2026-12-13

## Ownership and flow

`BuildDefinitionStore.cs` is a native file-based .NET tool. Core owns the
single-document compiler; native Artifacts captures, compiles and rechecks the
explicitly declared files of a multi-file authoring project. The tool compiles every
release-keyed source, verifies project application/family agreement and uses
`DefinitionRegistry` for global same-revision conflicts. It then derives a
deterministic index and canonical public snapshots. Core does not depend on
store curation, Browser or UI packages. Discovery does not evaluate definitions
or replace canonical admission.

The input root may be another checkout. It contains project folders, an
optional `curation/` folder holding only `<slug>.json` files for existing
projects, and an optional `README.md`. Each project folder contains one or more
authoring sources named `<slug>-<tag>.json`, `.yaml` or `.yml`. The tag must be
a safe version token equal to that source's `applicationVersions[0]`
(`store-version-mismatch` otherwise), and two files with one tag reject. A
multi-file project may additionally contain only files reached through declared
`./…` includes relative to that project folder, and their parent directories.
`curation`, `curation.json`, `releases` and `configurator.json|yaml|yml` are
reserved at the project root even when spelled with different case. A legacy
numeric `releases/<N>.json` or `<N>.json` source rejects. Multi-file capture requires a supported Linux
filesystem; a single authoring document does not use this capture path. A root
`README.md` is allowed. Root and descendant symlinks,
escaping/absolute paths, undeclared files, duplicate members, unknown members and
duplicate IDs reject. Files are read with a bounded stream rather than trusted
file-length allocation. Every source is admitted before output is created.
Output cannot overlap the source and existing symlinks reject before writes.
The tool assumes a stable checkout during generation; it is not a protected
native artifact writer and does not claim resistance to a concurrently hostile
filesystem. Answer-derived artifacts continue to belong to native Artifacts.

## Authoring, curation and bounds

The source's project declares `id`, `name`, `description`, `repository` and
`definitionLicense`; its shared compiler owns the field/output vocabulary and
runtime admission. Store redistribution requires the last three declarations
even when an independently used local source does not need them. Slugs derive
from the lowercase project ID by splitting dot/underscore/hyphen separators
and joining with hyphens. Collisions reject rather than allocate hidden IDs, and so does a slug that is a
hyphen prefix of another slug. No curation slug override exists.

### Release keys, development slot and aliases

A project's entries share one family and application ID. Each entry's
`compatibleVersions` starts as its own `applicationVersions`; curation can add
more. No tag may appear twice within a project, and one application/tag pair
may resolve to only one digest across the Store.

- `developmentVersion` names an existing entry that is still unreleased. Its
  canonical bytes may change between builds, and the baseline accepts that
  change. It must cover exactly its own tag, so it can't carry aliases or
  extra owner-declared versions.
- Removing `developmentVersion` freezes the entry at the real release. A
  frozen entry can't change bytes or return to development
  (`store-history-rewritten`).
- `versionAliases` maps a later released tag to an origin entry's tag. The
  alias only extends the origin's `compatibleVersions` in the index; it adds no
  snapshot. Aliases can't target another alias, shadow a declared version or
  be rebound once a baseline has published them. At most 128 tags per entry.
- Two sources whose canonical content matches after removing `revision` and
  `applicationVersions` reject with `store-schema-duplicate`. An unchanged
  release is therefore an alias, never a copied file.

Worked example. Today `store/islamu-event/islamu-event-v0.1.json` is the only
Event source, `applicationVersions[0]` is `v0.1`, and
`store/curation/islamu-event.json` sets `developmentVersion: "v0.1"`.
Maintainers edit that file in place. At the real Event v0.1 release the
development slot is removed and the bytes freeze. If Event v0.2 ships with the
same semantics, curation adds `"versionAliases": { "v0.2": "v0.1" }` and no file
is created. If v0.2 changes declarative semantics, maintainers add
`islamu-event-v0.2.json`, which publishes
`definitions/islamu-event/islamu-event-v0.2.json` beside the unchanged v0.1
snapshot.

Optional store-owned `curation/<slug>.json` has `schemaVersion: "0.0.1"`,
optional `tags`, optional `developmentVersion` and `versionAliases`, an
optional paired
`iconDataUri`/`iconLicense`/`iconAttribution` 3-tuple, and an optional bounded
`conformance` evidence block (`evidenceKind`: `format-only | fixture-verified | target-runtime-verified`,
`definitionDigest` matching the digest of the entry with the highest internal
revision, optional
`fixtureDigest` required for `fixture-verified`, `engineVersion`, ISO-8601
`recordedAt`, and a 16–512 character `claimBoundary` that fails closed on forged
signature or target-apply authority claims). Curated icons require a strict `data:image/png;base64,` URI decoding to
`<= 12 KiB` with an 8-byte PNG signature and square `IHDR` dimensions
`16..256` paired with non-empty `iconLicense` and `iconAttribution` strings;
external URLs and SVG payloads fail closed. Curation cannot provide
project/license/history metadata. Its closed schema (`$id: urn:islamu:configurator:store-curation:v0.0.1`)
is generated by the builder. `DefinitionStoreIndexParser`, `DefinitionStoreProject`,
`StoreProjectCardViewModel`, `StoreProject.razor`, and `StoreProjectDetailsDialog.razor`
validate and surface the evidence category in English and Arabic alongside an
explicit non-authority disclaimer. The bundled Store catalog ships three
projects: `minimal-self-hosted` (`1.0`), `islamu-event` (`v0.1` development,
`fixture-verified`), and clean-room MIT `grafana-oss` (`13.2.2`,
`target-runtime-verified`, no `iconDataUri` / zero third-party logo).
Runtime validation additionally enforces filesystem confinement, uniqueness,
source admission, identities and public-data limits.

| Member or collection | Bound |
| --- | --- |
| Curation document | 16 KiB; JSON depth 4; duplicate/unknown members reject |
| Project slug | 1–64 ASCII lowercase letters/digits/hyphens; no leading/trailing hyphen |
| Name / description / license | 128 / 2048 / 128 characters; trimmed, nonempty, control-free |
| Source repository | 2048 characters; absolute public HTTPS shape; no credentials, query or fragment |
| Tags | 0–16 unique lowercase slugs, 1–32 characters each |
| Source files | Direct `<slug>-<safe version token>` filenames with `.json`, `.yaml` or `.yml` only |
| Projects / entries | 1024 / 4096 total; at most 64 per project |
| Compatible versions | At most 128 per entry; development entries exactly 1 |
| Source / definition bytes | 4 MiB; Core's own nesting/vocabulary/field limits also apply |
| Generated index | 4 MiB; explicit rejection, never truncation |

License is public attribution text, not a machine-proven license approval.
Maintainers must verify distribution authority and terms. Repository links are
not fetched by the builder. Core rejects protected public literals and
initialization/suggestions covering protected descendants. The builder also
rejects choices on effective secret nodes, traversing declared properties, list
items, typed map values and every provider branch. It uses Core's
`FieldDefinition.SensitivityOf` for declared sensitivity and retains inherited
floors; sensitive enum vocabulary can remain public metadata.
Human review must still inspect prose, public
literals and purportedly public values: admission cannot classify every secret.
No private answers, executable hooks, imported image/font assets or install
commands enter this format.

## Generated contract

`--source <root> --output <directory> --write` generates `index.json` and
`definitions/{projectId}/{projectId}-{softwareVersion}.json` for every source
entry. It never writes into the source tree. The published snapshots are Core
canonical bytes, with no appended newline. Aliases add index tags, not files.
`--check` regenerates in memory and compares every expected byte and the
complete output inventory. Unexpected output fails. Schema output
defaults to `schemas/definition-store-curation.schema.json`; `--schema <path>`
selects another schema destination. The schema is separate from published data.
No timestamps, local paths, answers or publication receipts appear in output.

For changed output, choose a **new path** under an unserved, operator-owned
staging parent. An existing byte-current destination is a no-op; the builder
never updates a stale destination in place. It writes the complete package to
a private sibling and moves it into the new path only after the package and
auxiliary outputs are ready. Deployment is separate: verify with `--check`
and activate the complete package using the deployment owner's promotion
mechanism, never a sequential copy over served files. An interruption can
leave a staging sibling or completed auxiliary writes; it does not mutate the
old served package. There is no cross-filesystem or multi-output transaction.

Entries in one project must share application/family identity, and their
internal revisions must be distinct. Reusing an admitted revision with changed
canonical content rejects, as does assigning one family to several store
projects. Internal revision numbers rank entries and bind admission; they
belong to the shared maintainer source workflow and are never a filename or
operator-facing contract.

`--baseline <inventory>` reads a separately supplied generated `index.json`
and its public canonical snapshots. It admits bounded, unlinked files, checks
the closed index member vocabulary, positive distinct revisions, at most one
development entry, exact `<slug>-<softwareVersion>` snapshot paths, digests,
canonical bytes, complete file inventory and family/application/project
bindings. Every baseline entry must still exist in the candidate. Released
entries must keep their bytes and stay released, and every published
compatible version must remain on the same entry. Only the development entry
may change bytes. A legacy numeric index without `softwareVersion`,
`development` and `compatibleVersions` rejects. The
optional conformance record follows the existing curation rules and must name
an admitted snapshot digest in that baseline project. It grants no authority.
The baseline cannot overlap input, output or schema destinations. Baseline metadata
does not replace current source metadata. `--require-baseline` rejects omission;
local packaging without it establishes admission/freshness, not trusted history.

### Development baseline and content identity

Product and public contract versions remain `0.0.1` during development, including
breaking changes. The builder supports only the current authoring, runtime,
catalog and curation formats. Older local snapshots belong in ignored archives;
there is no format-specific cutover command or runtime compatibility reader.

Definition content identity remains independent, and catalog metadata isn't
schema history. Use `definition init --fork-from` with a fresh output source for
a deliberate new family, then `definition build`. Within a family, the Store
follows real software releases as described above. The baseline validator
refuses missing, rewritten, rebound or unsupported released history. Clients
still pin admitted content: a changed development entry reaches only freshly
admitted sessions, and an active session keeps its admitted revision and
digest.
Publication trust activation and remote release remain outside local generation.

For an Event definition update, verify exact compiled bytes across Event's
selected definition, the Configurator example, and the Store entry for that
software tag. Compare each released entry against its recorded bytes.
Bind curation evidence to the exact definition and fixture digests: parity of
canonical bytes does not replace fixture execution, and neither grants target
acceptance authority.

The native file app explicitly enables its JSON reflection runtime setting to
match the existing Core/JIT serialization contract. SDK file-app defaults
otherwise caused `authoring-invalid` before the first synthetic fixture could
be admitted. Core serialization was not replaced to work around that host
setting. The native self-test exercises recursive protected-choice rejection and
immutable-history guards. Actual store generation and freshness checks establish
local conformance, not publisher authentication, legal review or target acceptance;
executed counts belong to the candidate's operations record.

The index root has `schemaVersion: "0.0.1"` and `projects`. Projects use ordinal
`projectId` order; entries in `revisions` use ascending internal revision order. Each project has:

```text
projectId, name, description, sourceRepository, license, tags,
applicationId, familyId, revisions
```

Projects that declare a curated PNG icon also include the optional 3-tuple
`iconDataUri`, `iconLicense`, and `iconAttribution`.

Each `revisions[]` entry has:

```text
softwareVersion, development, compatibleVersions, revision, digest,
publisher, title, applicationVersions, entryPoints, locales, outputNames,
snapshotPath
```

`softwareVersion` is the file tag and `applicationVersions[0]`. `development`
marks the curated development slot. `compatibleVersions` is the Store's
selection claim: the definition's `applicationVersions` followed by reviewed
aliases. It is distinct from the canonical definition's own
`applicationVersions`. `revision` and `digest` exist for admission and
ranking only.

Family IDs use GUID `D` format; digest is lowercase 64-character SHA-256 from
Core canonical bytes. Application/version/entry/locale/output metadata comes
from the admitted definition. `snapshotPath` is relative to the generated
index folder. `Configurator.Catalog.Embedded.csproj` embeds the compiled index
and canonical snapshots as `Configurator.Store.*` manifest resources. Desktop
and Browser Workspace register `Configurator.Catalog.Embedded.EmbeddedDefinitionStoreProvider`
at startup. Presentation owns the `IDefinitionStoreProvider` contract, strict
index parser, results and view projections. CLI and Terminal build without the
adapter or its inputs. Native Artifacts is a dependency of the build tool only
and stays outside the Browser runtime.

Each adapter compilation runs `GenerateStoreAssets` on `store/` or the explicit
`DefinitionStoreSourceRoot`. Both ordinary and captured builds stage an index
and snapshots together in a fresh directory under `IntermediateOutputPath`.
`EmbedStoreAssets` includes only that invocation's generated JSON. The schema
stays outside that directory. A missing, changed or deleted input therefore
cannot reuse an earlier index. A generation failure stops compilation. The
build removes its own staging directory after compilation. Concurrent builds
with different inputs must use separate `--artifacts-path` and publication
directories to keep their compiled and packaged outputs independent.

The provider reads its own assembly in memory. Disposal closes admission
immediately. The last active or waiting reader releases the semaphore after
all admitted operations finish. Cancellation withdraws only the waiting
operation. The provider checks snapshot identity and digest against the
index before returning a successful open. Browser retains registry conflict
history via `DefinitionStoreCatalog`. It loads
discovery only before live answer custody. The public projection is
[definition-store.md](../public/definition-store.md).

In Browser, the `/` catalogue groups candidates by ordinal application identifier
for navigation only, hides `#catalogue-search` when fewer than four projects exist,
labels local templates vs directory projects (`data-project-origin`), keeps SHA-256
digest/family identity collapsed in `<details data-digest-disclosure>`, and pairs
direct workflow entry (`fresh`, `import`, `profile`) with read-only `/explore/{FamilyId}`
links. Canonical family/revision/digest remains the selection identity.
An unambiguous locally available candidate has the primary action; alternatives
remain in source details. Otherwise only a sole candidate has a primary action.
Directory configuration awaits `OpenAsync` admission before navigating to a
digest-pinned launch. Component disposal cancels pending reads; the catalog's
workspace and read generations reject stale publication. Project details retain
explicit software-version choice, with no extra confirmation after successful
admission. Inspector links use `/store/{projectId}?appVersion={exact version}`;
`FindCompatibleVersion` resolves the tag through `compatibleVersions`, so a
reviewed alias displays the requested version and opens the origin's exact
canonical digest. Invalid explicit versions report unavailable and never select
a fallback. `/launch` and remote URL selectors and custody are unchanged.
The obsolete `/store` catalogue alias and its local-host fallback are removed;
`/store/{projectId}` remains the project inspector.

Offline store discovery shares the WebAssembly application cache in `service-worker-assets.js`
because `Configurator.Catalog.Embedded` embeds `Configurator.Store.*` directly.
No runtime `definition-store/` fetch or uncached revision divergence occurs after
app installation. Retaining an admitted external definition remains a separate deliberate action.

## Validation and contribution lane

Run from the repository root with SDK 10.0.404 and workstation
`TMPDIR="$HOME/.cache/agent-tmp"`:

```bash
dotnet run eng/configurator/BuildDefinitionStore.cs -- --self-test
dotnet run eng/configurator/BuildDefinitionStore.cs -- --source store --output .tmp/definition-store --write
dotnet run eng/configurator/BuildDefinitionStore.cs -- --source store --output .tmp/definition-store --check
```

The self-test uses actual temporary files and real Core admission, including
source ambiguity, file/directory symlinks, duplicate/unknown/oversized curation,
unsafe links, duplicate or prefix-ambiguous slugs, mismatched identities,
secret defaults, revision conflicts, tag/filename mismatch, duplicate schemas,
alias and development-slot rules, the development-to-release freeze,
source/compiler equality and released deletion/rewrite/rebinding.
The read-only fork workflow checks out the explicit pull-request target commit
separately, generates the baseline using that commit's builder, and passes its
inventory with `--require-baseline`. Push validation uses the pre-push commit;
manual validation uses its selected commit. A target without a store can provide
an empty bootstrap inventory; an existing store without its owner fails closed.
Pinned Actions, no secrets or publication preserve fork validation's scope.
Value-free codes and aggregate
counts are the only diagnostics; source content and private filesystem paths
are never printed.

## Initial source provenance

> **Historical record.** This section describes the numbered snapshot layout
> that preceded the release-keyed Store. Its `releases/<N>.json` paths no longer
> exist in `store/`; the current Event source is
> `store/islamu-event/islamu-event-v0.1.json`. The mechanisms and provenance
> below remain accurate history.

### Event workflow adoption (historical)

Revision 5 added `nextActions` and scalar `suggestedFrom` metadata through the
existing authoring compiler. The example and store sources were each revised
against their own canonical revision 4 anchor with `definition revise`; both
anchors identified family `f79259e8-af23-49b0-8d8d-6e371cc96080`.
Identity is preserved rather than assigned by the store builder. Native example
generation compiles `examples/islamu-event/definition.json`; the builder of that era created
only the missing numbered snapshot for revision 5 and left revisions 1 to 4
unchanged.

Environment proposes configuration-manifest for
`/hosting/configurationManifest/mode` Bootstrap or ValidateOnly, tenant-package
for `/hosting/deploymentMode` MultiTenant, and operator-identity when
`/identity/operatorIdentity/operatorId` exists. Operator-identity proposes
legal-drafts with optional priority when `/operatorIdentity/document/operatorId`
exists. This is editorial relevance, without legal necessity or approval.

The seven mappings join the same operating legal entity's `isOfficialInstance`,
`jurisdictionCountryCode`, `legalName`, `operatorId`, `operatorKindCode`,
`publicName` and `websiteUrl` from `/identity/operatorIdentity/` to
`/operatorIdentity/document/`. Public source ancestry and sensitive destination
floors remain intact. The source kind enum and URI website are narrower than
the destination strings. Every suggestion requires the source operator ID,
independent of task selection; inactive retained source values remain eligible.
Destinations describe proposed independently editable drafts without host
identity, official-status or signing authority. English metadata and Arabic
positional overrides travel through the same compiler.

`OutputGuidanceProviderTests` exercises actual public provider compilation,
hosting predicates, explicit transfer from inactive sources, absent-ID refusal,
and synthetic manually supplied artifact parity against immutable revision 4.
The [public recipe](../public/definition-cookbook.md#event-follow-up-tasks-and-independently-editable-identity-drafts)
explains operator behavior. Local owner checks do not qualify Browser interaction,
assistive technology, target acceptance, signing or package publication.

In that layout, numbered Event snapshots 1 to 3 were retained byte-identical,
and snapshot 4 was built from the revision 4 source, byte-identical to the
example definition of the time, so the example and the store shared one family.
Revision 4 humanized raw titles
and choice labels, removes exporter diagnostics from descriptions, adds the
`recipient-authorities` section to the primary journey and expresses plain dotenv
outputs as bindings. It also replaces the flat `env.*` keys and the nineteen
`select.feature.*` toggles with nested objects: optional areas are included by
being present, `platform` opens through `initialValue: {}`, shared conditions sit
on their group once, and the setup secret uses `requiredWhen`. Answers therefore
have a new nested shape. Golden comparison against the revision 3 snapshot (with the
flat fixtures) shows identical artifacts for every answer fixture, and per-area
readiness probes match the former toggles.

The historical provenance record for the former minimal-self-hosted revision 2
snapshot and the former Event public snapshot describes byte-identical native copies of
first-party public resources at their original paths:
`examples/minimal-self-hosted/setup-definition.json` and
`src/Configurator.Browser/Definitions/islamu-event.public.json`.
Those historical paths are not current source owners. The former Event snapshot
is not the revision 5 workflow release described above. Both originals come from Configurator commit
`7a244ee1af60129d30f95e11522088851ccb9493`. The neutral source blob is
`ba3a88b9d5d49fc87b9d7cf27c7c99f56b34c65e`; the Event source blob is
`fd2e868f4bd7cbd2358ddd5d8a5ec6c3a10436ed`. Native `cmp` verifies the copies.
Generated canonical SHA-256 digests are
`f984d9652fd6df55a7842fcbf1a27bec4c3cf7bc6c48ca50f4b1554822bce157`
and `6cd8341015d119501b6ffdca358bef6e6cc74363a5cd85ab6dadc7110a48155f`,
respectively; native `sha256sum` independently verifies generated bytes.
The neutral historical formatting remains untouched and canonicalization only
changes its generated representation. Current compact sources compile into
new revisions when canonical content changes; the current Event conformance
source and canonical definition live under `examples/islamu-event/` and are
produced by Event's pinned compiler handoff. The Event snapshot retains the existing
Configurator MIT transfer authority documented in
[Foundation](extraction/FOUNDATION.md) and
[IP Governance](legal/IP_GOVERNANCE.md). Its metadata license describes this
distributed definition, not the Event application or third-party components.
No new external implementation, dependency or asset was imported.
