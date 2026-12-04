# Launch Integration & Deep Linking

Application maintainers can embed direct setup links in their documentation, READMEs, and web portals. When clicked, these deep links launch ISLAMU Configurator in the user's browser, load the application's configuration definition, and guide the user through form entry.

Definition evaluation, answer validation and preparation run client-side via
WebAssembly. App assets and public definitions can be fetched before answer
custody; answers and artifacts do not belong in links, requests or public
caches. Secret entry requires explicit consent in each new workspace.

The home catalogue at `/` offers direct **Configure** actions for exact sources.
Optional `/store/{projectId}` details preserve explicit revision selection; the
former `/store` catalogue alias is removed. An unavailable requested revision
never silently selects another. If a launch stops working after reload, reopen
the original definition file or public link: session-only definitions and
previous answers are not automatically restored.

A public definition link with an explicit valid `entry` opens that task directly
after bounded definition admission and selector validation. A link without an
explicit output retains definition inspection before opening the workspace.

When a definition declares deployment choices, the workspace shows its recipe
and component scope before the form. These choices are local configuration
answers; launch links do not supply them or broaden the selected scope. See
[deployment metadata](definition-reference.md) and the [browser guide](browser.md)
for compatible choices, scoped readiness and deliberate destination exports.

---

## The Launch & Configuration Flow

The deep-link journey separates definition delivery from local answer collection and file generation:

```mermaid
sequenceDiagram
    autonumber
    actor User as Operator / User
    participant Docs as Target App Docs / UI
    participant Browser as Browser Client (WASM)
    participant Pub as Publisher Web Server

    User->>Docs: Clicks "Configure Visually" link
    Docs->>Browser: Opens /open#src=... or /launch/<guid>
    Note over Browser: Configurator WASM boots locally
    Browser->>Pub: HTTP GET (fetches public definition JSON)
    Pub-->>Browser: Returns canonical definition
    Note over Browser: Validates schema & verifies SHA-256 digest pin
    Browser->>User: Renders interactive, guided form
    User->>Browser: Enters local answers & secrets
    Note over Browser: Secret inputs stay strictly in local memory
    User->>Browser: Clicks "Export Configuration"
    Browser-->>User: Deliberate file download (.env / JSON / YAML)
```

1. **Launch Request:** The user clicks a deep link from your project's website or repository.
2. **Local Boot:** Configurator's static WebAssembly client boots in the operator's browser.
3. **Definition Pinning:** Configurator fetches the public canonical definition and pins its revision and SHA-256 digest inside a collapsed **Source details** disclosure, letting the operator inspect settings read-only (`/explore/{FamilyId}`) or pick from three task cards (**Start fresh**, **Use an existing configuration**, or **Open a saved profile**).
4. **Interactive Setup & In-Place Settings:** The operator acknowledges workspace custody and
   completes questions. Secret entry starts disabled; enabling it is a separate
   per-workspace action. Concise localized guidance (`en`/`ar`) directly beside the
   secret-consent checkbox (`#secret-consent`) and on `/help#custody` reminds
   direct-launch operators that hosted web code and browser extensions can still
   observe active browser secrets, confirms that the static Browser performs zero
   SecretKit, vault, or target-host connections, and points directly to
   secret-deferred draft export and native Desktop, Terminal, or CLI clients for
   high-value credentials. Opening **Settings** during active configuration displays
   settings in place with a **← Return to configuration** action while keeping answers,
   drafts, and secret consent intact; leaving the launch route still triggers discard confirmation and invalidates workspace state.
5. **Deliberate Export:** The operator copies or downloads restricted output.
   Secret-deferred drafts remain incomplete and restricted. Browser exports
   cannot enforce native owner-only/create-only protection or target acceptance.

---

## Launch Approaches

Configurator supports two types of deep links:
1. **Publisher Source Links (`/open#src=...`):** Host your definition on your own web server or CDN.
2. **Bundled Store Links (`/launch/<family-guid>?...`):** For definitions packaged into the Configurator PWA.

---

## 1. Publisher Source Links (`/open`)

Publisher links allow an application author to host canonical runtime JSON
without a central directory. This **URL template** is not an official deployment
or a working publisher endpoint. Replace both origins and use the digest and
selectors from your compiled definition; the shown digest/version come from the
maintained neutral example:

```text
https://<configurator-origin>/open#src=https%3A%2F%2Fpublisher.example%2Fsetup-definition.json&digest=1950bcbb679b4ca1fe9c1ec8a6c72d7a128a41db5c13d604046916f6dbec421c&appVersion=1.0&entry=setup&locale=en
```

Standalone `.env.schema` is a separate, local selection in the Browser’s
`/open` page. Do not send it as `src`, attach a dialect as a URL parameter, or
use a standalone workspace as a link, revision or profile target. The operator
selects both the dialect and the file; see [Browser local open](browser.md#open-a-standalone-environment-schema).
For a JSON/YAML project root with includes, use native `definition build`
first. Link only to its separately reviewed, canonical definition.

### Parameter Reference for `/open`

All parameters are specified within the **URL fragment** (`#`) using standard URL encoding:

| Parameter | Type | Maximum Length | Requirement | Description |
|---|---|---|---|---|
| `src` | URL | 2,048 chars | **Required** | The percent-encoded, absolute HTTPS URL to the public canonical JSON definition. |
| `digest` | Hex string | 64 chars | **Recommended** | The canonical SHA-256 digest. Pinning prevents unexpected upstream modifications. |
| `appVersion` | String | 64 chars | Optional | The exact application version to select from the definition's declared versions. |
| `entry` | String | 128 chars | Optional | The specific entry point identifier (defaults to first declared entry). |
| `locale` | String | 35 chars | Optional | A declared locale; omission uses the definition's localization default. |

If an explicit `entry` matches a declared output-selector option, the fresh
workspace selects that output through its normal answer edit. Omitting `entry`
leaves the definition's initialization in control; the first-entry fallback is
metadata, not an answer. Later edits and omissions are not overwritten when a
view rerenders. Definitions without a matching output selector do not infer
answer keys from entry names.

Names are closed, unique and case-sensitive. Selector values use admitted ASCII
letters, digits, `.`, `-` and `_`; version matching is exact, not a semantic
version range. The entire fragment is bounded to 4,096 characters. A supplied
digest is checked against canonical content, not raw downloaded whitespace.
Without a digest the admitted session still pins its computed digest, but the
link has not pinned content in advance. Neither form authenticates a publisher.

> [!IMPORTANT]
> The `src` URL must point to a **compiled canonical JSON definition** (`dist/revisions/1.json`), not an authoring YAML file. YAML sources can be loaded via local file upload.

### Why Use URL Fragments (`#`) Instead of Query Parameters (`?`)?

Configurator deliberately mandates URL fragments (`#`) for `/open` parameters rather than query strings:

1. **Request-Line Separation:** Fragments are not sent in the Configurator
   page's HTTP request line. This does not hide the URL from delivered scripts,
   extensions, clipboard history or the person sharing it.
2. **Definition Fetch Privacy:** The definition request omits credentials and
   referrer and uses `no-store`. The publisher still receives a request for its
   public definition; fragments are not an anonymity mechanism.
3. **Pure Client Routing:** The WebAssembly client parses the fragment after booting, maintaining strict client-side custody.

---

## Enabling Cross-Origin Resource Sharing (CORS)

Because the user's browser fetches the definition directly from your web host, your web server must allow cross-origin GET requests.

The following are **illustrative host-configuration fragments**, not Configurator
runtime configuration or verified deployment recipes. Apply only the fragment
appropriate to your own server and verify its response headers. Reapplying a
server configuration changes your public hosting behavior; it does not change
an already pinned workspace.

### Nginx

```nginx
location /setup-definition.json {
    add_header Access-Control-Allow-Origin * always;
    add_header Access-Control-Allow-Methods "GET, OPTIONS" always;
    add_header Access-Control-Allow-Headers "Content-Type" always;
    default_type application/json;
}
```

### Caddy

```caddy
example.com {
    @definition path /setup-definition.json
    header @definition {
        Access-Control-Allow-Origin *
        Access-Control-Allow-Methods "GET, OPTIONS"
        Access-Control-Allow-Headers "Content-Type"
    }
}
```

### AWS S3 / CloudFront

Add this CORS configuration to your S3 bucket permissions:

```json
[
  {
    "AllowedHeaders": ["*"],
    "AllowedMethods": ["GET"],
    "AllowedOrigins": ["*"],
    "ExposeHeaders": [],
    "MaxAgeSeconds": 3600
  }
]
```

> [!TIP]
> If remote admission or CORS blocks retrieval, obtain an authorized local
> public definition and load it through local-file selection before entering
> answers. Local upload admits authoring or runtime JSON/YAML; it does not add a
> proxy, target login or remote private-network authority.

---

## 2. Bundled Definition Links (`/launch`)

For definitions present in the active registry, use GUID links. Bundled
definitions are available independently of the optional
[Definition Store](definition-store.md). This **URL template** selects the
maintained neutral family on your own host:

```text
https://<configurator-origin>/launch/4d8950ad-972c-4357-8605-7a7c89c05a17?appVersion=1.0&entry=setup&locale=en
```

- **Path:** Must contain the canonical lowercase D-format family GUID.
- **Query Parameters:** Supports `appVersion`, `entry`, `locale`, `digest`, and optional returning-user `mode` (`fresh`, `import`, or `profile`).
- `mode` opens the requested workspace task panel after definition admission and startup complete; it never auto-enables secret consent, opens a file chooser, or reads local files automatically.
- With `appVersion`, resolution chooses the highest compatible registered
  revision, subject to any digest pin. If both version and digest are omitted,
  exactly one registered revision is required; ambiguous selection rejects.
- Query length is at most 1,024 characters. Unknown, repeated or invalid
  selectors reject rather than silently falling back.
- The session retains the admitted definition and digest. Reopening starts a
  new workspace; registry refresh cannot silently upgrade current answers.

---

## 3. The 1-Click Upgrade Diff Route (`/diff`)

Maintainers can direct users to semantic configuration breaking changes directly from GitHub release notes:

```text
https://<configurator-origin>/diff?id=immich&from=v1.9.0&to=v2.0.0
```

* **Desktop Integration:** If the operator has Configurator Desktop installed, the `configurator://` protocol handler can launch Desktop directly, automatically locating saved local profiles (`~/.config/islamu-configurator/profiles/<app-id>/`) and showing the diff report with zero manual input.
* **Web Integration:** Prompts operators to drop their existing `.env` or `answers.json` into the browser to display newly mandatory settings, renamed keys, and deprecated variables.

---

## 4. Embeddable Documentation Quickstart Widgets (`/embed`)

Project documentation sites can embed Configurator directly inside getting-started pages:

```html
<iframe src="https://<configurator-origin>/embed?schema=https%3A%2F%2Fraw.githubusercontent.com%2Fyour-org%2Fyour-app%2Fmain%2Fconfigurator.json"
        width="100%" height="600" frameborder="0" sandbox="allow-scripts allow-downloads">
</iframe>
```

The embed layout provides an ultra-compact viewport of the same compiled Blazor WebAssembly engine, allowing users to configure deployments without navigating away from the project documentation.

---

## Launch Security Boundaries

To protect users against malicious redirects or network tampering, Configurator enforces strict boundary checks:

- **Bounded Public HTTPS:** Source URLs must be absolute HTTPS, without
  credentials, query or fragment; redirects reject. Local/private literal
  addresses, single-label hosts and `.local`/`.localhost` suffixes reject.
  This syntactic host filter does not resolve DNS or prove network isolation.
- **Size Bounds:** Remote definitions are streamed up to a strict **4 MiB** limit. Larger payloads are immediately aborted.
- **Fetch Lifetime:** Retrieval has a ten-second timeout and is forbidden
  during live answer custody or offline operation. Previously retained public
  definitions can support offline reopening; answers are not retained.
- **Non-Executable Data:** Definitions are pure data. Configurator executes no JavaScript, shell commands, or dynamic templates from imported definitions.
- **Admission Before Answers:** Schema, capabilities, selectors and optional
  digest pin must pass before workspace entry. Public display labels and family
  GUIDs are not authentication, curation or permission to apply configuration.

An admitted definition can use ordinary root properties, a typed root map or a
discriminated root branch. They use the same local workspace, language selection
and explicit secret consent. Root placement does not add retrieval or target
permissions.

Opening another project does not transfer the current answers. If Developer
contains pending text, resolve it with Apply, Discard or Stay first. Apply updates
the current workspace only; leaving can still require a separate confirmation
to discard that workspace. Stay or a cancelled confirmation keeps the current
project. Invalid text remains available for correction after a failed Apply.
Revoking consent immediately retires the private Developer document and history,
without waiting for either decision. See the [Browser Guide](browser.md) for
the public editing scope and protected-field controls.

---

## Where to Go Next

- **Ready to author a definition?** Follow the [Integrate Your Tool](integrate-your-tool.md) guide.
- **Curious about browser privacy?** Read the [Browser Guide](browser.md) for details on memory handling and export.
- **Contributing to the public catalog?** Check out the [Definition Store](definition-store.md).
- **Understanding our product vision?** Read the [Product Vision](../internal/PRODUCT_VISION.md) and [Marketing & Adoption Strategy](../internal/MARKETING_AND_ADOPTION_STRATEGY.md).
