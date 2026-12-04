# Public definition store

Anyone can propose a project folder through a pull request. Store inclusion is
reviewed public distribution; it does not authenticate a publisher, certify
compatibility or grant permission to apply configuration. Configurator also
opens local definitions and independent public HTTPS links without this store.

## Layout

The Store is keyed to the target software's releases, not to authoring edits.
Each project folder holds one authoring file per distinct schema, named
`<slug>-<exact software tag>.json`, `.yaml` or `.yml`. Store-owned curation
lives centrally in `curation/<slug>.json`:

```text
store/
├── README.md
├── curation/
│   ├── grafana-oss.json
│   ├── islamu-event.json
│   └── minimal-self-hosted.json
├── grafana-oss/grafana-oss-13.2.2.yaml
├── islamu-event/islamu-event-v0.1.json
└── minimal-self-hosted/minimal-self-hosted-1.0.json
```

The tag in a filename must equal that file's first `applicationVersions`
entry. `islamu-event-v0.1.json` declares `applicationVersions: ["v0.1"]`,
Grafana declares `13.2.2` and the minimal example declares `1.0`. Start with
the [minimal example](minimal-self-hosted/minimal-self-hosted-1.0.json). Its
project declares the name, description, public repository and the license
applicable to distributing the definition. The shared authoring compiler
derives runtime fields, outputs, identity and discovery metadata from that
source. Independent maintainers use the same source without joining the store.

On a supported Linux host, an entry can declare a multi-file project. Every
include is project-root-relative and verified as a regular file. Only declared
sources and their parent directories are allowed. `curation`, `curation.json`,
`releases` and `configurator.*` are reserved names inside a project folder.
Single-document authoring doesn't require project capture.

The folder slug is the project ID in lowercase with dots, underscores and
hyphens separated by single hyphens. No slug override exists, and a slug that
is a hyphen prefix of another slug rejects. Optional `curation/<slug>.json`
adds tags, an offline icon, conformance evidence and the version controls
below. See the generated
[curation schema](../schemas/definition-store-curation.schema.json). Neither
curation nor a contributor file can select the history authority.

## Development, release and aliases

**Development slot.** `curation/islamu-event.json` sets
`developmentVersion: "v0.1"`. Event v0.1 is unreleased, so maintainers edit
`islamu-event/islamu-event-v0.1.json` in place. Don't create
`islamu-event-v0.2.json` or pretend a software release happened just to record
an edit. A development entry covers exactly its own tag and can't carry
aliases. A newer packaged build supersedes earlier development content only for
freshly admitted sessions; an active session keeps the revision and digest it
admitted.

**Release freeze.** When the target software actually ships a tag, remove
`developmentVersion`. From then on the file's canonical bytes are immutable.
The CI baseline rejects any later rewrite (`store-history-rewritten`) and
refuses to turn a released entry back into a development slot.

**Unchanged later release.** If the next software release keeps the same
declarative semantics, map it in curation instead of adding a file:

```json
{ "schemaVersion": "0.0.1", "versionAliases": { "v0.2": "v0.1" } }
```

The alias extends the origin's `compatibleVersions` in the catalog. It adds no
snapshot, and once published it can't be rebound to another origin. A second
file whose schema matches an existing one, apart from revision and versions,
rejects with `store-schema-duplicate`.

**Changed release.** Changed declarative semantics need a new
`<slug>-<exact software tag>` source, for example
`islamu-event/islamu-event-v0.2.json`. Its public canonical path is
`definitions/islamu-event/islamu-event-v0.2.json`. The previous file stays
byte-identical.

## Content and privacy

Submit only material you may distribute under its stated terms. Keep private
answers, credentials, populated secret choices, connection strings and private
explanatory text out of every file. Definitions may declare secret fields for
later local entry. Review includes public-data and rights checks; passing the
builder can't establish ownership or recognize every private value in prose.
No hooks, install commands, plugins, scripts, images or answer workspaces belong
in the store. Paths and links are bounded and symbolic links are rejected.

## Validate

Run from the repository root with SDK 10.0.404:

```bash
dotnet run eng/configurator/BuildDefinitionStore.cs -- --self-test
dotnet run eng/configurator/BuildDefinitionStore.cs -- --source store --output .tmp/definition-store --write
dotnet run eng/configurator/BuildDefinitionStore.cs -- --source store --output .tmp/definition-store --check
```

`--write` generates the curation schema, the static `index.json` and one
canonical snapshot per source file under `definitions/<slug>/`. It never writes
into `store/`. Do not hand-edit generated output. Choose a new, unserved
`--output` path for changed content. The builder doesn't overwrite an existing
stale output directory; finish and check the new package before making it
available. `--check` verifies byte-for-byte freshness and the complete output
inventory. CI supplies `--baseline <pinned-target-inventory> --require-baseline`
from a separate target-commit checkout, so deleting or rewriting contribution
files can't erase released history.

## Identity and versions

Product and public contract versions remain `0.0.1` throughout development.
The Store catalog and curation discriminator is `schemaVersion: "0.0.1"`; that
value is a format version, not schema history. Only the latest format is
supported. Old development snapshots may remain in ignored local archives, not
active Store inputs or compatibility readers.

Three version ideas stay separate:

- The **software tag** (`v0.1`, `13.2.2`, `1.0`) names the target release and
  the file.
- `compatibleVersions` lists the tags a catalog entry serves: the definition's
  own `applicationVersions` plus reviewed aliases. It is a Store claim, not the
  canonical definition's content.
- The internal family/revision and digest bind canonical content for admission.
  Revision numbers don't appear in filenames or operator choices.

A deliberate fork uses `definition init --fork-from` with a fresh output source,
then `definition build`. Inspect each maintained source for its current family
instead of copying an old documented GUID. Local generation doesn't establish
publication authority.

Event definitions remain MIT-transferred Configurator material. Event's
application and third-party components retain their own terms.

See the [contribution guide](../CONTRIBUTING.md),
[public store guide](../docs/public/definition-store.md) and
[engineering contract](../docs/internal/DEFINITION_STORE.md).
