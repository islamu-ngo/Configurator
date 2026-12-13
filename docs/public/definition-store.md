---
description: "Discover bundled public configuration definitions offline across Desktop and Browser, or contribute your application to the definition store."
---

# Public Definition Store

The Definition Store is a reviewed catalog of configuration definitions compiled directly into `Configurator.Catalog.Embedded` and shipped offline inside both the ISLAMU Configurator Desktop and Browser clients.

It allows operators to discover and configure popular self-hosted applications with a single click, completely offline, without needing to author, host, or download raw definition files manually.

---

## How Store Bundling Works

Definitions contributed to the repository are validated, compiled, and embedded into the dedicated catalogue assembly at build time:

```mermaid
flowchart LR
    SRC["store/ folder<br/>• &lt;slug&gt;/&lt;slug&gt;-&lt;tag&gt;.json / yaml<br/>• curation/&lt;slug&gt;.json"] --> BUILD["BuildDefinitionStore.cs<br/>(Validates constraints & schemas)"]
    BUILD --> ASSETS["Configurator.Catalog.Embedded.dll<br/>(Embedded Configurator.Store.* resources)"]
    ASSETS --> CLIENTS["Desktop & Browser Clients<br/>(Zero runtime HTTP or JS fetches)"]

    style SRC fill:#e1f5fe,stroke:#0288d1,stroke-width:2px
    style BUILD fill:#fff3e0,stroke:#e65100,stroke-width:2px
    style ASSETS fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px
    style CLIENTS fill:#e8f5e9,stroke:#2e7d32,stroke-width:2px
```

1. **Repository Sources:** Maintainers store human-readable definitions in `store/<project-slug>/`.
2. **Compilation:** `BuildDefinitionStore.cs` validates schema adherence, checks that released entries stay byte-identical, and generates search manifests into an intermediate build directory.
3. **Assembly Embedding:** MSBuild embeds the generated `index.json` and canonical snapshots directly into `Configurator.Catalog.Embedded` (`Configurator.Store.*` manifest resources), distributing them identically to Desktop and WebAssembly packages.
4. **Offline Browsing:** Both Desktop (`Open`) and Browser (`/`) query `EmbeddedDefinitionStoreProvider` from local memory, allowing full search and configuration even without network connectivity.

---

## Discovering Definitions in the Browser Client

When you open the Configurator WebAssembly application:

1. **Choose a project:** Open the home catalogue. On wide viewports (`>= 960 px` in Browser, `>= 700` units in Desktop), projects appear as compact 2-per-row landscape cards displaying a `76×76` offline PNG logo (or deterministic monogram), software version badge, concise summary, and `[Explore]` / `[Configure]` actions. Definitions are grouped by their exact application identifier; matching titles alone never combine projects.
2. **Search and Filter:** When four or more catalog projects are present, filter applications by name, keywords, or curated category tags (e.g. `monitoring`, `database`, `proxy`); smaller catalogues omit the redundant search bar.
3. **Start Configuration:** Use **Configure** for the explicitly identified available source, or jump directly to **Use an existing configuration**, **Open a saved profile**, or the read-only **Explore** view (`/explore/{FamilyId}`). A directory choice is checked against its exact indexed identity before the workspace opens in the same action.
4. **Inspect Details, Conformance Evidence & Choose Alternatives:** Select the card's `ⓘ` **Project details** modal (or **Source details** disclosure / project page `/store/{projectId}`) to inspect curated icon copyright attribution (`iconLicense` / `iconAttribution`), family GUIDs, declared outputs, other software versions, publisher metadata, SHA-256 digests, and auditable **Conformance evidence** (`format-only`, `fixture-verified`, or `target-runtime-verified`, bound to the latest definition digest and an explicit claim boundary) without cluttering the catalog card. Store listings always disclose that verification scope grants neither cryptographic signatures, publisher authentication, nor target apply permission. Multiple ambiguous candidates require an explicit choice; no entry is silently selected as latest.
5. **Choose a software version:** Project details at `/store/{projectId}?appVersion={exact version}` let you pick the version your software runs and configure it directly. A reviewed alias shows the version you asked for and opens its origin's exact canonical digest. An unavailable requested version reports an error instead of substituting another.

Application identifiers and publisher labels organize navigation, not trust.
The catalogue lives at `/`; the former `/store` alias is removed. Exact
directory details remain at `/store/{projectId}`, optionally with
`?appVersion=`.

> [!NOTE]
> Alongside the bundled Store catalog, **Open** remains fully operational in both Desktop and Browser for loading local files or explicit credential-free public HTTPS links.

The Store catalog, curation and definition contracts use the fixed development
version `0.0.1`. Only the current format is supported; older local copies belong
in ignored archives. That fixed value is a format version, not schema history.

Store entries follow the target software's releases:

- **Unreleased development.** ISLAMU Event has one file,
  `store/islamu-event/islamu-event-v0.1.json`, matching its
  `applicationVersions[0]` of `v0.1`. Central `store/curation/islamu-event.json`
  marks `developmentVersion: "v0.1"`, so maintainers edit that file in place.
  A newer packaged build replaces its content only for freshly admitted
  sessions; an open session keeps the digest it admitted.
- **Released and unchanged later.** After the real release freezes `v0.1`, a
  later release with the same semantics gets a `versionAliases` entry (for
  example `"v0.2": "v0.1"`). No new file is added.
- **Released with changes.** Changed declarative semantics get a new
  `islamu-event-v0.2.json`, published at
  `definitions/islamu-event/islamu-event-v0.2.json`. The released `v0.1` file
  never changes.

The browser doesn't migrate private answers between entries. Local compilation or
catalog inclusion does not authenticate a publisher or prove target acceptance.

---

## ISLAMU Event v0.1 development entry

`store/islamu-event/islamu-event-v0.1.json` is the only Event file. It uses
family `f79259e8-af23-49b0-8d8d-6e371cc96080` and `fixture-verified`
conformance bound to its current digest. Its fixture evidence covers offline
configuration preparation, not live sign-in, image compatibility or host
startup. Because `v0.1` is still a development slot, compare the exact digest
with an Event delivery before treating them as equal; a matching family alone
proves nothing.

### Historical note: earlier numbered snapshots

Before the release-keyed layout, the Store kept numbered Event snapshots for
revisions 1 through 9. Those files are no longer active Store inputs. The
summary below records what the workflow revisions introduced.

Revision 5 added conditional follow-up tasks and seven explicitly reviewed
bootstrap-to-document identity suggestions. The
[provider recipe](definition-cookbook.md#event-follow-up-tasks-and-independently-editable-identity-drafts)
describes their conditions and same-entity meaning. These are proposed editable
drafts; they do not establish target acceptance, signing authority or legal
approval. Missing operator IDs produce no identity suggestions, and legal
drafts remain an optional editorial companion.

Revision 8 unified the example, Store and upstream `ISLAMU/Event` definitions
in one family, with zero `G12` quality advisories in English and Arabic and
first-party local CSPRNG secret profiles separated from third-party manual
credentials. Revision 9 separated credential authority from AT Protocol
enablement. Metadata adoption left manually supplied artifact values unchanged.

## Grafana OSS 13.2.2 clean-room entry

`store/grafana-oss/` provides an independently authored MIT definition for
Grafana OSS `13.2.2` in `grafana-oss-13.2.2.yaml`
(`familyId: c9091324-8fc2-42ed-a659-95b708d4c0a4`, monogram fallback with no copied Grafana logo or trademark). Its
`target-runtime-verified` conformance metadata records a transient loopback
Docker proof against
`grafana/grafana@sha256:ac461fb352abc50da10a51c7d02462e9c05488f11f53f14b3ad79a8145f638a0`
confirming `/api/health` HTTP `200`, `GF_SERVER_DOMAIN`, `GF_USERS_ALLOW_SIGN_UP`,
and Graphite `datasource.yaml` provisioning, while explicitly disclaiming
upstream connectivity, signatures, or target apply authority.
Generation is local public-data preparation, with no publication or trust
activation. The [engineering contract](../internal/DEFINITION_STORE.md)
owns the native commands and history checks.

## Proposing a Project to the Store

Anyone may submit a pull request to add an open-source application to the official store catalog under [`store/`](../../store/README.md).

### 1. Directory Structure

Each application lives in a dedicated subdirectory named after the project slug:

```text
store/
├── curation/
│   └── example-service.json          # Optional Store curation
└── example-service/
    └── example-service-2.4.0.yaml    # Authoring source for software tag 2.4.0
```

The filename tag must equal the source's first `applicationVersions` entry.
You can keep one authoring document or, on a supported Linux host, declare
additional regular source files through `includes`. Each `./…` path is
relative to that application's directory. Keep only the declared sources and
their parent directories there. The names `curation`, `curation.json`,
`releases` and `configurator.*` are reserved inside a project folder. The
builder publishes one canonical JSON per source file at
`definitions/<slug>/<slug>-<tag>.json`; clients never fetch fragments.

### 2. Curation Metadata (`curation/<slug>.json`)

To add search tags or version controls, add an optional `store/curation/<slug>.json` adhering to the [curation schema](../../schemas/definition-store-curation.schema.json):

```json
{
  "schemaVersion": "0.0.1",
  "tags": ["monitoring", "metrics", "dashboard"],
  "versionAliases": { "2.4.1": "2.4.0" }
}
```

- **`schemaVersion`**: Must be `"0.0.1"`. It names the curation format, not schema history.
- **`tags`**: Up to 16 unique lowercase alphanumeric tags (max 32 characters each).
- **`developmentVersion`**: Optional tag of an unreleased entry that maintainers may edit in place. It must name an existing file and can't carry aliases.
- **`versionAliases`**: Optional map from a later released tag to the existing origin tag whose semantics it reuses. An alias can't shadow a declared version or point at another alias, and published aliases can't be rebound.
- The folder name is always the derived slug; there is no slug override.
- **`iconDataUri`, `iconLicense`, & `iconAttribution`**: Optional strictly offline 3-tuple (`data:image/png;base64,...`, `<= 12 KiB` decoded PNG, square `IHDR` `16..256`) paired with non-empty SPDX/copyright license and attribution strings. External image URLs and SVG payloads are rejected fail-closed.

---

## Contributor Step-by-Step Workflow

Follow these steps to contribute a new definition:

### Step 1: Author Your Source

Create `store/<project-slug>/<project-slug>-<exact software tag>.yaml` (or `.json`) following the authoring standards in [Integrate Your Tool](integrate-your-tool.md).

> [!IMPORTANT]
> Definitions must describe only public, non-sensitive configuration templates. Never commit real passwords, private API keys, or proprietary internal hostnames.

### Step 2: Validate and Compile the Store

Run the definition store builder tool from the repository root:

```bash
# Verify internal builder rules
dotnet run eng/configurator/BuildDefinitionStore.cs -- --self-test

# Write the catalog index and canonical snapshots to a new output path
dotnet run eng/configurator/BuildDefinitionStore.cs -- \
  --source store \
  --output .tmp/definition-store \
  --write

# Verify the output is fresh and complete
dotnet run eng/configurator/BuildDefinitionStore.cs -- \
  --source store \
  --output .tmp/definition-store \
  --check
```

Use a new unserved output path when rebuilding changed content. `--write`
doesn't replace a stale output directory and never writes into `store/`.
Check the new candidate before packaging or deployment. Commit only the
authoring source, any declared fragments and optional curation.

### Step 3: Run Pull Request Validation

Push your changes to a branch and open a pull request on GitHub. CI automatically validates your PR against the baseline commit:
- Verifies that all YAML and JSON files conform to their respective schemas.
- Ensures released entries have not been modified, deleted or turned back into development slots.
- Ensures published aliases still point at the same origin and that no two files share a schema.

---

## Store Contribution Checklist

Before opening your pull request, verify that:

- [ ] The directory name in `store/<slug>` contains only lowercase letters, numbers, and hyphens.
- [ ] The source file is named `<slug>-<tag>` with the tag equal to its first `applicationVersions` entry.
- [ ] The source specifies an open-source `project.definitionLicense` (e.g. `MIT`, `Apache-2.0`).
- [ ] `project.repository` is an absolute HTTPS URL to the public upstream repository.
- [ ] Every secret field is classified as `sensitivity: secret` and has no default value.
- [ ] The source passes `definition lint --quality --strict` with zero advisories (`exitCode: 0`).
- [ ] An unchanged later release uses `versionAliases`, not a copied file.
- [ ] `BuildDefinitionStore.cs --check` succeeds locally with zero errors.

---

## Where to Go Next

- **Authoring details?** Read the comprehensive [Definitions Reference](definitions.md).
- **Maintainer lifecycle?** See [Integrate Your Tool](integrate-your-tool.md).
- **Packaging the store?** Learn how to build store assets in [Packaging](packaging.md).
