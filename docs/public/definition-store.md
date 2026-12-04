---
description: "Discover bundled public configuration definitions offline across Desktop and Browser, or contribute your application to the definition store."
---

# Public Definition Store

The Definition Store is a reviewed catalog of configuration definitions compiled directly into `Configurator.Presentation` and shipped offline inside both the ISLAMU Configurator Desktop and Browser clients.

It allows operators to discover and configure popular self-hosted applications with a single click, completely offline, without needing to author, host, or download raw definition files manually.

---

## How Store Bundling Works

Definitions contributed to the repository are validated, compiled, and embedded into the shared Presentation assembly at build time:

```mermaid
flowchart LR
    SRC["store/ folder<br/>• configurator.json / yaml<br/>• curation.json<br/>• releases/*.json"] --> BUILD["BuildDefinitionStore.cs<br/>(Validates constraints & schemas)"]
    BUILD --> ASSETS["Configurator.Presentation.dll<br/>(Embedded Configurator.Store.* resources)"]
    ASSETS --> CLIENTS["Desktop & Browser Clients<br/>(Zero runtime HTTP or JS fetches)"]

    style SRC fill:#e1f5fe,stroke:#0288d1,stroke-width:2px
    style BUILD fill:#fff3e0,stroke:#e65100,stroke-width:2px
    style ASSETS fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px
    style CLIENTS fill:#e8f5e9,stroke:#2e7d32,stroke-width:2px
```

1. **Repository Sources:** Maintainers store human-readable definitions in `store/<project-slug>/`.
2. **Compilation:** `BuildDefinitionStore.cs` validates schema adherence, checks revision immutability, and generates search manifests into an intermediate build directory.
3. **Assembly Embedding:** MSBuild embeds the generated `index.json` and canonical revision snapshots directly into `Configurator.Presentation` (`Configurator.Store.*` manifest resources), distributing them identically to Desktop and WebAssembly packages.
4. **Offline Browsing:** Both Desktop (`Open`) and Browser (`/`) query `EmbeddedDefinitionStoreProvider` from local memory, allowing full search and configuration even without network connectivity.

---

## Discovering Definitions in the Browser Client

When you open the Configurator WebAssembly application:

1. **Choose a project:** Open the home catalogue. On wide viewports (`>= 960 px` in Browser, `>= 700` units in Desktop), projects appear as compact 2-per-row landscape cards displaying a `76×76` offline PNG logo (or deterministic monogram), revision badge, concise summary, and `[Explore]` / `[Configure]` actions. Definitions are grouped by their exact application identifier; matching titles alone never combine projects.
2. **Search and Filter:** When four or more catalog projects are present, filter applications by name, keywords, or curated category tags (e.g. `monitoring`, `database`, `proxy`); smaller catalogues omit the redundant search bar.
3. **Start Configuration:** Use **Configure** for the explicitly identified available source, or jump directly to **Use an existing configuration**, **Open a saved profile**, or the read-only **Explore** view (`/explore/{FamilyId}`). A directory choice is checked against its exact indexed identity before the workspace opens in the same action.
4. **Inspect Details, Conformance Evidence & Choose Alternatives:** Select the card's `ⓘ` **Project details** modal (or **Source details** disclosure / project page `/store/{projectId}`) to inspect curated icon copyright attribution (`iconLicense` / `iconAttribution`), family GUIDs, declared outputs, alternate revisions, publisher metadata, SHA-256 digests, and auditable **Conformance evidence** (`format-only`, `fixture-verified`, or `target-runtime-verified`, bound to the latest definition digest and an explicit claim boundary) without cluttering the catalog card. Store listings always disclose that verification scope grants neither cryptographic signatures, publisher authentication, nor target apply permission. Multiple ambiguous candidates require an explicit choice; no revision is silently selected as latest.
5. **Inspect a directory revision:** Optional project details let you choose an exact revision and configure it directly. An unavailable requested revision reports an error instead of substituting another.

Application identifiers and publisher labels organize navigation, not trust.
The catalogue lives at `/`; the former `/store` alias is removed. Exact
directory details remain at `/store/{projectId}`.

> [!NOTE]
> Alongside the bundled Store catalog, **Open** remains fully operational in both Desktop and Browser for loading local files or explicit credential-free public HTTPS links.

The Store catalog, curation and definition contracts use the fixed development
version `0.0.1`. Only the current format is supported; older local copies belong
in ignored archives. Content identity remains independent: a changed definition
needs a new immutable revision or a deliberate fresh-family fork. Existing
family/revision identities are never repinned, and the browser does not migrate
private answers. Local compilation or
catalog inclusion does not authenticate a publisher or prove target acceptance.

---

## Event provider revision 5

Revision 5 adds conditional follow-up tasks and seven explicitly reviewed
bootstrap-to-document identity suggestions. The
[provider recipe](definition-cookbook.md#event-follow-up-tasks-and-independently-editable-identity-drafts)
describes their conditions and same-entity meaning. These are proposed editable
drafts; they do not establish target acceptance, signing authority or legal
approval. Missing operator IDs produce no identity suggestions, and legal
drafts remain an optional editorial companion.

Maintainers use `definition revise` against the existing canonical definition
for each source, then compile the example and generate the store. Preserve each
source's family; never infer identity from matching project names. Revision `8`
unified the example, Store and upstream `ISLAMU/Event` definitions in family
`f79259e8-af23-49b0-8d8d-6e371cc96080` (with `fixture-verified`
conformance metadata, zero `G12` quality advisories in English and Arabic, and
first-party local CSPRNG secret profiles separated from third-party manual
credentials). For a later revision, match the Event release's family, revision
and compiled definition digest against the selected Store entry before using it.
An older entry is not equivalent to a newer Event definition just because the
family matches. All retained release files are immutable. Metadata adoption
leaves manually supplied artifact values unchanged.

The local revision `9` entry separates credential authority from AT Protocol
enablement. Its fixture evidence covers offline configuration preparation,
not live sign-in or image compatibility. Use the exact revision and digest
when comparing it with an Event delivery.

## Grafana OSS 13.2.2 clean-room entry

`store/grafana-oss/` provides an independently authored MIT definition for
Grafana OSS `13.2.2` (`familyId: c9091324-8fc2-42ed-a659-95b708d4c0a4`, revision
`2`, monogram fallback with no copied Grafana logo or trademark). Its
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
store/example-service/
├── configurator.yaml      # Maintainer authoring source
├── curation.json          # Optional: tags and search metadata
└── releases/
    └── 1.json             # Generated canonical runtime definition
```

You can keep one authoring document or, on a supported Linux host, declare
additional regular source files through `includes`. Each `./…` path is
relative to that application's directory. Keep only the declared sources and
their parent directories there, apart from the optional `curation.json` and
`releases/`. Those two names are reserved and cannot be included. The Store
still distributes one canonical JSON per revision; clients never fetch fragments.

### 2. Curation Metadata (`curation.json`)

To add search tags or specify a custom slug, include an optional `curation.json` adhering to the [curation schema](../../schemas/definition-store-curation.schema.json):

```json
{
  "schemaVersion": "0.0.1",
  "tags": [
    "monitoring",
    "metrics",
    "dashboard"
  ],
  "slug": "example-service",
  "slugReason": "Matches standard upstream container image name"
}
```

- **`schemaVersion`**: Must be `"0.0.1"`.
- **`tags`**: Up to 16 unique lowercase alphanumeric tags (max 32 characters each).
- **`slug` & `slugReason`**: If the directory name differs from the project ID in `configurator.yaml`, explain the reason in `slugReason` (16–512 characters).
- **`iconDataUri`, `iconLicense`, & `iconAttribution`**: Optional strictly offline 3-tuple (`data:image/png;base64,...`, `<= 12 KiB` decoded PNG, square `IHDR` `16..256`) paired with non-empty SPDX/copyright license and attribution strings. External image URLs and SVG payloads are rejected fail-closed.

---

## Contributor Step-by-Step Workflow

Follow these steps to contribute a new definition:

### Step 1: Author Your Source

Create your `store/<project-slug>/configurator.yaml` following the authoring standards in [Integrate Your Tool](integrate-your-tool.md).

> [!IMPORTANT]
> Definitions must describe only public, non-sensitive configuration templates. Never commit real passwords, private API keys, or proprietary internal hostnames.

### Step 2: Validate and Compile the Store

Run the definition store builder tool from the repository root:

```bash
# Verify internal builder rules
dotnet run eng/configurator/BuildDefinitionStore.cs -- --self-test

# Compile missing releases and write catalog snapshots
dotnet run eng/configurator/BuildDefinitionStore.cs -- \
  --source store \
  --output .tmp/definition-store \
  --write

# Verify that all releases are valid and committed
dotnet run eng/configurator/BuildDefinitionStore.cs -- \
  --source store \
  --output .tmp/definition-store \
  --check
```

Use a new unserved output path when rebuilding changed content. `--write`
does not replace a stale output directory or edit existing release snapshots.
Check the new candidate before packaging or deployment. For a new project,
commit the generated `store/<project-slug>/releases/1.json` with the authoring
entry and any declared fragments.

### Step 3: Run Pull Request Validation

Push your changes to a branch and open a pull request on GitHub. CI automatically validates your PR against the baseline commit:
- Verifies that all YAML and JSON files conform to their respective schemas.
- Ensures existing historical releases have not been modified or deleted.
- Verifies that new revisions correctly increment the revision integer.

---

## Store Contribution Checklist

Before opening your pull request, verify that:

- [ ] The directory name in `store/<slug>` contains only lowercase letters, numbers, and hyphens.
- [ ] `configurator.yaml` specifies an open-source `project.definitionLicense` (e.g. `MIT`, `Apache-2.0`).
- [ ] `project.repository` is an absolute HTTPS URL to the public upstream repository.
- [ ] Every secret field is classified as `sensitivity: secret` and has no default value.
- [ ] Generated `releases/<revision>.json` was created using `BuildDefinitionStore.cs --write` and passes `definition lint --quality --strict` with zero advisories (`exitCode: 0`) included in the git commit.
- [ ] `BuildDefinitionStore.cs --check` succeeds locally with zero errors.

---

## Where to Go Next

- **Authoring details?** Read the comprehensive [Definitions Reference](definitions.md).
- **Maintainer lifecycle?** See [Integrate Your Tool](integrate-your-tool.md).
- **Packaging the store?** Learn how to build store assets in [Packaging](packaging.md).
