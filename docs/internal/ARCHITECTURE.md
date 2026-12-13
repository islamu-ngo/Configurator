# Architecture Overview

> **Audience:** Contributors | AI agents
> **Status:** Implemented
> **Owner:** Contributor Experience
> **Last Verified:** 2026-12-13
> **Source Anchors:** `PROJECTS.md`, `src/`, `docs/internal/CORE_DEFINITION_CONTRACT.md`, `docs/internal/PRESENTATION_STATE.md`

ISLAMU Configurator is a layered, offline-first configuration preparation utility.
It evaluates local answers against an admitted data-only definition and prepares
candidate native files. The target application independently decides whether
those files are semantically valid, authorized and safe to apply.

This page explains owners and control flow. [Governance](GOVERNANCE.md#dependency-rules)
owns the compiled dependency policy; [PROJECTS.md](../../PROJECTS.md) owns project
locations and verification commands. [Support and evidence](STATUS.md) separates
implemented mechanisms from actual-host qualification.

## Component Architecture

The eleven projects under `src/` declare eighteen direct product references.
Each arrow identifies a compilation dependency. The separate Worker publication
and the build-time catalogue generator run outside the browser application.
See the [layer decision](adr/ADR-layered-client-boundaries.md) for ownership,
alternatives and verification.

```mermaid
graph TD
    subgraph Clients ["Presentation Clients & Static Transport"]
        CLI["Configurator.Cli<br/>(Machine Automation)"]
        TERM["Configurator.Terminal<br/>(Terminal.Gui v2 TUI)"]
        DESK["Configurator.Desktop<br/>(Avalonia GUI)"]
        BROWSER["Configurator.Browser<br/>(Static Blazor WASM)"]
        WORKSPACE["Configurator.Browser.Workspace<br/>(Razor UI)"]
        WORKER["Configurator.Browser.Worker<br/>(Local profile operations)"]
        HOST["Configurator.Browser.Host<br/>(Static File Container)"]
    end

    subgraph Shared ["Shared Coordination & Protected I/O"]
        PRES["Configurator.Presentation<br/>(Workspaces, Forms & Generations)"]
        ART["Configurator.Artifacts<br/>(Protected Native Writes)"]
        CATALOG["Configurator.Catalog.Embedded<br/>(Public definitions)"]
    end

    subgraph Engine ["Domain Core"]
        CORE["Configurator.Core<br/>(Definitions, Validation & Composition)"]
    end

    CLI --> CORE
    CLI --> ART

    TERM --> PRES
    TERM --> ART
    TERM --> CORE

    DESK --> PRES
    DESK --> ART
    DESK --> CORE
    DESK --> CATALOG

    BROWSER --> WORKSPACE
    WORKSPACE --> CORE
    WORKSPACE --> PRES
    WORKSPACE --> CATALOG
    WORKER --> CORE
    CATALOG --> PRES
    CATALOG --> CORE

    PRES --> CORE
    ART --> CORE

    classDef host fill:#eee,stroke:#999,stroke-dasharray: 5 5;
    class HOST host;
```

> [!NOTE]
> `Configurator.Browser.Host` is an optional, decoupled static file server. It has zero product dependencies, contains no answer-processing logic, and serves only compiled public assets.

## Data Flow Pipeline

Interactive clients coordinate the following preparation flow through
Presentation. CLI invokes Core and Artifacts directly; it does not instantiate
the interactive workspace or depend on Presentation. Browser export uses its
own consent-gated browser adapter, not the native publisher.

```mermaid
flowchart LR
    DEF["Definition<br/>(YAML / JSON)"] -->|"Admission & Digest"| CORE["Configurator.Core<br/>(Admission / Validation)"]
    ANS["AnswerSnapshot<br/>(Immutable Answers)"] -->|"Answers"| CORE
    CORE -->|"ValidationFacts & Diagnostics"| PRES["Configurator.Presentation<br/>(Workspace & FormModel)"]
    PRES -->|"Single-Pass Preparation"| COMP["DefinitionBundleComposer<br/>(Composition Pipeline)"]
    COMP -->|"Restricted Bytes"| ART["Configurator.Artifacts<br/>(Protected Publication)"]
    ART -->|"Create-Only File"| DISK[("Native Filesystem<br/>(.env / JSON / YAML)")]
    COMP -.->|"Blob / Clipboard (Transient)"| BROWSER_EXP["Browser Export<br/>(Consented Download)"]

    classDef transient fill:#fef,stroke:#d08;
    class BROWSER_EXP transient;
```

1. **Definition Admission:** `DefinitionCodec` parses JSON/YAML, computes the canonical SHA-256 digest, and snapshots metadata into an immutable `Definition`.
2. **Answer Snapshotting:** `AnswerSnapshot` captures user inputs into an immutable, clone-isolated structure.
3. **Core Validation:** `DefinitionValidator` evaluates requirements, constraints, and activation conditions, emitting value-free `Diagnostics`.
4. **Presentation Coordination:** `DefinitionFormModel` manages transaction gates, edit revisions, and section projections.
5. **Single-Pass Composition:** `DefinitionBundleComposer` prepares all active artifacts in declared order from one validated snapshot.
6. **Protected Publication:** `ProtectedArtifactBundlePublisher` executes create-only Linux writes, recording per-file outcomes in an immutable receipt.

Preparation and publication are separate operations. A successful preparation
does not establish a filesystem write, and a write does not establish target
acceptance. Bundle publication preflights destinations, then installs files in
order with per-file create-only semantics. A later failure can leave an installed
prefix; there is no whole-bundle rollback. See
[protected output](PROTECTED_ARTIFACTS.md) for receipts and recovery.

## Key Abstractions

| Abstraction | Owning Project | Role & Responsibility |
|---|---|---|
| `Definition` | `Configurator.Core` | Immutable admitted definition containing fields, conditions, artifact projections, and canonical digest. |
| `AnswerSnapshot` | `Configurator.Core` | Thread-safe, immutable snapshot of user answers; isolates business logic from UI state. |
| `DefinitionValidator` | `Configurator.Core` | Pure evaluation engine returning readiness, field states, and value-free diagnostics. |
| `DefinitionArtifactComposer` | `Configurator.Core` | Generates deterministic native artifact bytes (`.env`, JSON, YAML) from validated answers. |
| `DefinitionDraftArtifactComposer` | `Configurator.Core` | Prepares secret-deferred draft artifacts with explicit completion pointers for local manual completion. |
| `DefinitionFormModel` | `Configurator.Presentation` | Form facade managing edit revisions, typed presence, and section projections under a mutation gate. |
| `PresentationWorkspace` | `Configurator.Presentation` | Manages atomic operation settlement, generation fencing, and subscriber notifications across operations. |
| `ProtectedArtifactBundlePublisher` | `Configurator.Artifacts` | Executes Linux create-only, no-replace file writes with per-file status recording and receipt generation. |
| `BoundedFileInput` | `Configurator.Artifacts` | Asynchronous file reader isolated from UI dispatchers with strict size limits and buffer disposal. |
| `SetupCliApplication` | `Configurator.Cli` | Spectre-based CLI command runner emitting pre-sized JSON receipts with sanitized view digests. |

## Layer Rules & Dependency Constraints

Contributors and automated agents must adhere to strict architectural dependency rules:

- **`Configurator.Core` owns semantics without adapter dependencies:** Admission,
  validation and projection are in-memory mechanisms. `CompositionCompiler`
  accepts ordered JSON/YAML fragments under one aggregate budget. It has no
  directory source, native import or filesystem dispatch. Native acquisition
  belongs to `Configurator.Artifacts.Composition`; see the
  [directory acquisition decision](adr/ADR-native-directory-acquisition.md).
- **`Configurator.Presentation` is Browser-Safe:** It depends only on `Core`. It coordinates in-memory UI state, form indexes, and workspace generations. It must **never** reference `Artifacts` or perform filesystem I/O.
- **`Configurator.Artifacts` Owns Native File Access:** It depends only on `Core`. It contains native file operations and enforces Linux create-only permissions.
- **Browser custody.** The bootstrap references Workspace. Workspace consumes only browser-safe libraries. Explicit export uses browser capabilities and carries no native file protection. Dedicated Worker requests carry workspace, revision, generation and consent authority. Service workers receive only public assets.
- **Catalogue delivery.** Desktop and Workspace compose `EmbeddedDefinitionStoreProvider` through the Presentation port. Local open and batch preparation work without discovery.
- **Native Clients Coordinate Shared Layers:** `Configurator.Terminal` and `Configurator.Desktop` reference `Presentation`, `Artifacts`, and `Core` to provide native experiences. `Configurator.Cli` references `Artifacts` and `Core`.
- **`Configurator.Browser.Host` is Standalone:** It has zero project references to any `Configurator.*` library, serving purely as a static asset container.

## Strategic Integration Boundaries

> [!NOTE]
> **Planned:** The integrations below describe deferred future plans ([proposed encrypted profiles and target-apply ADR](adr/ADR-encrypted-local-profiles-and-target-apply.md)); current `src/` implements offline definition evaluation, read-only import comparison, and create-only Linux artifact output.

1. **Secret Management & PaaS Delta-Apply Boundary (`ISLAMU SecretKit` & Coolify):**
   * `ISLAMU SecretKit` operates on the **runtime secret consumption plane** inside target applications (such as ISLAMU Event), using scoped stack/span memory (`SecretMaterial.Use(...)`) with immediate zeroing.
   * `Configurator` operates on the **setup and provisioning plane**. On native Desktop, Terminal, and CLI surfaces, future optional export sinks will push validated secrets or upgrade deltas directly into **Infisical**, **Azure Key Vault**, or **Coolify** (`PATCH /api/v1/applications/{uuid}/envs/bulk` with `is_shown_once: true`) via explicit operator confirmation. The ISLAMU public instance and current static WebAssembly Browser package remain target-disconnected, with zero persistent answer storage and no secret-manager/PaaS proxy. Native `configurator://` handoff remains their provisioning route.
   * **Transport and credentials ([accepted 2026-11-14](adr/ADR-secret-store-integration-and-credential-sources.md)):** Infisical and Azure Key Vault operations use `ISLAMU SecretKit` in-process in the native pilots; vendor CLIs never handle secret values or mutations. A CLI may only be an explicit, operator-selected credential source (Azure `AzureCliCredential`). Azure interactive sign-in uses the operator's own Entra client ID. Infisical starts with Universal Auth; OIDC Auth is the documented expansion.
   * **Separate connected Browser ([accepted direction 2026-11-16, unimplemented](adr/ADR-self-hosted-connected-browser-and-public-static-boundary.md)):** after native provider pilots, a separately packaged self-hosted host may reuse the local WebAssembly editor and delegate explicitly reviewed target deltas to an operator-owned authenticated connector. SecretKit operations stay server-side, preferably using server-side target aliases and credentials. The connected host is not a mode of `Configurator.Browser.Host`; it requires separate custody, authentication, SSRF, memory and partial-outcome contracts. Core/Presentation acquire no HTTP/provider dependency, and target applications retain semantic and apply authority.
2. **Desktop Profile Store & Protocol Handshake:**
   * The `configurator://` protocol handler will enable handoffs from web release notes and deep links to local native desktop sessions.
   * Desktop will catalog **immutable per-revision encrypted `.cfgvault` snapshots** under `~/.config/islamu-configurator/profiles/<app-id>/<env>/` across environments (`development`, `staging`, `production`), supporting `compare-only`, `import-upgrade-only`, and `inspectable-encrypted` modes unlocked via OS keyring convenience + Argon2id passphrase fallback.
3. **Day-2 Semantic Diff Engine:**
   * AST-based version diffing will extend current [`DefinitionImport`](IMPORT_COMPARISON.md) checks to compare active snapshots against new schema releases, isolating newly required variables, assisting renamed keys, and safely retiring deprecated settings.

For full strategic details, see [Product Vision](PRODUCT_VISION.md) and [Marketing & Adoption Strategy](MARKETING_AND_ADOPTION_STRATEGY.md).

> [!CAUTION]
> Never introduce circular references, invert layer boundaries, or import target application assemblies (such as Event or Keycloak) into Configurator.

## Build and Verification

For exact build preconditions, targeted test commands, and package validation procedures across all projects, consult [PROJECTS.md](../../PROJECTS.md).
