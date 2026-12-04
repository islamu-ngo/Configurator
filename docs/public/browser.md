# Browser Configuration (Blazor WebAssembly)

> **Audience:** Operators | Integrators | Contributors
> **Status:** Implemented browser workspace; target acceptance remains separate
> **Owner:** Browser
> **Last Verified:** 2026-11-28
> **Source Anchors:** `src/Configurator.Browser/`, `src/Configurator.Presentation/`, `docs/internal/LAUNCH_CONTRACT.md`

ISLAMU Configurator Browser is a static, client-side web application built with Blazor WebAssembly and MudBlazor. It prepares configuration artifacts for validation by the target application without installing native software.

All form processing, schema validation, and file composition execute entirely inside your browser's local sandbox. No configuration answers or generated files are ever transmitted to an application server.

## Published scope

The AOT client has been inspected at desktop and mobile widths, including typed
maps/providers, null/reset/suggestion, localized public help, RTL presentation
and consent revocation. A real staged worker did not replace a live workspace.
Warmed public Store discovery and pinned snapshot admission worked with the asset
host stopped. These observations are separate from headless assertions and do
not qualify every browser or assistive technology.
These earlier observations do not qualify the new artifact-comparison journey;
its published Release/AOT and custody evidence is recorded separately in
[Operations](../internal/OPERATIONS.md).

Contributors can validate explicitly supplied synthetic interaction measurements
with the native [measurement tool](../internal/BROWSER_UI.md#synthetic-interaction-evidence).
It preserves first-use costs, every sample and outlier, and separate feedback,
completion and settlement intervals. A passing synthetic record is not evidence
that an unmeasured Browser, device or assistive technology meets those budgets.
The [public collection fixtures](../internal/BROWSER_UI.md#public-collection-fixtures)
provide reproducible nested-tree, wide-object, map/list, correction and
multi-file inputs. Their generated hashes and independent expected files make
measurement inputs checkable; generating them does not measure the Browser.
Repeated control-identity lookup uses admitted schema metadata for mapping keys
and current row tokens for lists. This reduces repeated work without changing
answers, consent or stale-edit checks; timing acceptance still requires the
published-payload measurements described above.
Field reads also reuse their current admitted coordinates, while moved list
rows and replaced workspaces retain the existing revision checks.
Unchanged inner text controls can reuse their rendered output while their parent
refreshes current edit callbacks. Value, consent, masking and validation changes
retain normal updates; earlier captured callbacks remain fenced.

## Typed editing and language

Definitions can declare deployment recipes and component scopes. The workspace
shows these choices before the form. Choose a compatible recipe and scope
together; a narrower scope changes required answers, eligible imports and files.
Readiness describes that selected scope, so component configuration does not
claim that the whole deployment or the target application is ready. Changing
detail or language does not change the selected scope.

Changing scope retains inactive answers transiently for switching back, but
excludes them from prepared files. Secret revocation clears secret leaves across
all scopes. Pending Developer edits use Apply, Discard or Stay before a context
change; Stay keeps the current context and document.
Developer environment editing uses an eligible declared destination. When several
are available, choose one explicitly or use the declared primary destination;
changing it also resolves pending document edits before replacing the editor.

Each file remains available separately. **Copy all** preserves named file
boundaries for multiple files; it is a labelled document, not one runnable
environment file. **Download all** packages multiple files in a ZIP with their
declared names. Aggregate delivery allows at most 64 files, 4 MiB of source
bytes, and separately 4 MiB of final clipboard or archive bytes including
headers. If an aggregate exceeds a limit, use per-file delivery. Downloads and
clipboard contents already released to the operating system cannot be recalled.
Actual browser and assistive-technology qualification of these new controls and
aggregate delivery is separate from automated component and byte-content tests.

The current Event definition starts at Environment, Standalone and all applicable
components, with a Basics section. The selected recipe and scope determine which
addresses, providers and prerequisites are relevant. Initialization does not
enable a target integration or secret consent. All five output tasks remain
available, and an explicit launch entry selects its matching declared task once. Later supplied
choices, explicit false and omissions take precedence over initialization.
Opening an older pinned definition retains that definition's own behavior.

The workspace edits the admitted schema directly. Typed maps keep literal keys,
including dots and slashes, separate from editor paths. Add an entry, edit its
declared value and remove it deliberately; compound values do not require an
unrestricted JSON text area. Duplicate keys, invalid bounded paths and additions
beyond the declared `maxProperties` or engine ceiling are rejected without
changing answers, including when a nested edit would create a missing container.
Provider alternatives use the declared discriminator
and show only the selected branch. Changing a provider replaces its old payload.

Typed maps and provider alternatives also work at the configuration root.
The root is always present and cannot be omitted. Its reset action retires the
supplied override and previous child editors. Array rows use **Remove item**
rather than field omission or reset.

Choice labels are display text, not answer values. Equal labels can represent
different typed enum members. Field actions distinguish supplied null, omission,
reset to declared initialization eligibility, and explicit suggestion adoption.
Requiredness does not create absent child objects: use the supply action when
you want an empty container. Invalid drafts remain local and block preparation
until corrected or deliberately removed.

For definitions declaring several locales, use **Language** to change existing
public labels and guidance. The initial language is the definition's declared
default unless the launch selects another admitted locale. Missing translations
fall back to base text. Automatic direction follows locale metadata; an explicit
direction preference still wins. Language changes do not edit answers, invalidate
prepared files, convert numeric units, or reload the workspace.

The public app package includes the .NET globalization data needed to format
values in a declared workspace locale even when the browser started in another
language. This does not translate definition-authored text or expand the
provider's English/Arabic interface translations.

Unsupported required editing capabilities refuse before answer collection.
Required or invalid work remains reachable even when optional settings or a
journey are hidden. Correction links resolve typed property/row/map-entry
coordinates only for their current input revision and automatically expand any
collapsed section group containing the target setting. Private map keys and values
are not diagnostic or URL identifiers.
Each field reads the correction reasons for its current coordinates. Editing a
value, reordering map entries or removing a row replaces those reasons; a
message from an earlier revision does not follow a different key or row.
Locked secret fields link to the single workspace consent disclosure
(`Review workspace secret consent`) without automatically enabling consent, and
the password-manager independent custody explanation appears once at that
consent disclosure rather than repeating on every secret field.

---

## Data Custody & Security Architecture

Configurator Browser maintains strict isolation between static asset hosting and runtime execution:

```mermaid
flowchart LR
    subgraph Host ["Hosting Origin (Web Server)"]
        ASSETS["Static Assets<br/>(WASM, JS, CSS, HTML)"]
    end

    subgraph Client ["Browser Sandbox (Client Device)"]
        WASM["Blazor WASM Runtime<br/>(Form Validation & Engine)"]
        MEM[("Local Memory<br/>Transient Answers & Drafts")]
        EXPORT["Blob / Clipboard Engine<br/>(Client-Side File Generation)"]
    end

    ASSETS -->|"One-time HTTP Download"| WASM
    WASM <-->|"Read & Validate in RAM"| MEM
    MEM -->|"Export on User Action"| EXPORT
    EXPORT -->|"Download / Copy"| USER[("User Disk / Target Files")]
```

> [!WARNING]
> **Browser Environment & Custody Considerations:**
> While Blazor WebAssembly executes locally and sends no answer data to the web host, browser environments cannot enforce OS-level file permissions (such as Linux `0600`) or prevent malicious browser extensions from inspecting DOM memory. For high-value production secrets, prefer the native [Desktop](desktop.md), [Terminal](terminal.md), or [CLI](cli.md) clients on a trusted workstation.

**The public and static packages have no secret-manager, PaaS or live connectivity-probe access.** The ISLAMU public instance and the default self-hosted static Browser never connect to Infisical, Azure Key Vault, Coolify or another management target, never hold their credentials, and never execute live endpoint tests (such as gRPC, TLS/ALPN, SMTP or OIDC probes). On the ISLAMU public instance this is a permanent product boundary—both for custody/technical isolation (browsers cannot open raw TCP/TLS/SMTP sockets or native HTTP/2 gRPC streams, and an ISLAMU proxy would create an open SSRF/port-scanning service) and to avoid conditioning operators to hand live infrastructure tokens, internal ports or external-origin CORS exceptions to a third-party hosted website (see the [public trust and anti-conditioning rationale](../internal/TRUST_BOUNDARY_AND_ANTI_CONDITIONING.md)). By contrast, optional local password/secret entry in the static Browser remains available behind an off-by-default per-workspace lock, secret-deferred drafts and strict zero-network operation because assisted secret generation and validation are core to preparing configuration files without forcing native installation. ISLAMU will not operate a credential, target or probe proxy; the planned `configurator://` handoff (plus copyable secret-free local diagnostic commands for planned native connectivity checks) is the public route to native verification and provisioning.

A **separate self-hosted connected package is planned, not implemented**. It would keep editing, validation, encryption and file composition in WebAssembly while an operator-owned authenticated connector performs only explicitly reviewed target deltas, preferably using server-side target aliases and credentials. It is not a setting or hidden capability in the current static package. Public/static operation remains unchanged, target operations remain subject to provider authorization, and no connected image is currently distributed. See the [hosting and custody decision](../internal/adr/ADR-self-hosted-connected-browser-and-public-static-boundary.md) for rationale, alternatives and security gates, and the [secret-store decision](../internal/adr/ADR-secret-store-integration-and-credential-sources.md) for provider transport.

---

## Why WebAssembly Interactivity

Configurator uses standalone Blazor WebAssembly rather than Blazor Server:

- **Local Data Custody:** Forms, validation rules, and file preparation execute client-side. The hosting server acts solely as a static file CDN.
- **Offline Capability:** Once assets are cached, operators can disconnect from the network and complete configurations entirely offline.
- **AOT Performance:** Release builds use ahead-of-time (AOT) WebAssembly compilation to minimize interactive latency and provide snappy form navigation.

Blazor Server and Interactive Auto were rejected because server-side circuits would retain interactive workspace state and input events, require connectivity and make answer custody depend on runtime selection. The planned connected package retains this WebAssembly editor: only an explicitly reviewed target operation would cross the network. See [why the deployment modes remain separate](../internal/adr/ADR-self-hosted-connected-browser-and-public-static-boundary.md#local-webassembly-remains-the-editor-in-every-mode).

---

## Using the Workspace

### Related output tasks and reviewed values

Definitions with several output tasks show an **Output task** selector in the
workspace. A definition with one output, or several simultaneous files without
task selection, gains no related-task prompts.

Preparation alone does not trigger guidance. After an acknowledged copy or
download request, the Files view can offer authored related tasks. Coverage
remains partial until every eligible artifact has an acknowledged action.
Clipboard copies and download requests remain distinct; a browser download
request does not prove that a file was saved.

Choosing a task never copies answers automatically. If eligible retained values
exist, review the source/destination pairs first. Existing answers, explicit
omissions and invalid drafts start unchecked. Select a row deliberately to
replace that destination, or choose **Switch without copying**. Cancel preserves
the current task and answers. Inline dynamic suggestions open the same review.

Protected previews remain masked even with secret-entry consent. Public
previews may be shortened for readability; applying a selected row uses its
full validated value. An answer edit retires the review and stales earlier
export evidence. Locale/view changes preserve export evidence. Revocation,
workspace clearing and disposal retire held authority and transient history.
Applying selected values and switching tasks is one accepted change and one
undo entry.

Related tasks are announced politely after export without moving focus.
Deliberate review/navigation focuses its destination. English and Arabic use
the same shared eligibility and masking rules.

### Loading Definitions

Start at **Choose a project**. Definitions are grouped by exact application identifier, never by title alone, distinguishing built-in local templates (`built-in`) from bundled [Definition Store](definition-store.md) catalog entries (`directory`). When four or more projects are available, a search box filters cards dynamically; when fewer than four projects exist, the redundant filter bar stays hidden. Each card exposes plain-language task actions (**Configure** / **Start fresh**, **Use an existing configuration**, and **Open a saved profile**) plus a read-only **Explore** route, admitting exact snapshots cleanly before opening a workspace. **Source details** keeps family GUIDs, alternate revisions, and SHA-256 digests collapsed inside an expandable disclosure (`<details data-digest-disclosure>`) until inspected. Ambiguous multi-revision candidates require a deliberate choice.
Matching family, revision and digest identify the same content; a publisher label
does not establish authenticity or target approval.

**Open a local file or public link** (`/open`) is the secondary entry for your own definition.
Local `.json` or `.yaml` files are limited to 4 MiB; compact maintainer sources
compile locally. Public links use the bounded, credential-free HTTPS admission
flow before answer collection. After admission, family, revision and computed SHA-256
digest stay inside a collapsed **Source details** disclosure while three plain-language
task cards (**Start fresh**, **Use an existing configuration**, and **Open a saved profile**)
launch the matching workflow without reading files or enabling secret consent automatically.
Inside the workspace, the same returning-user workflows remain available on demand from the visibly labeled trailing **Workspace utilities** rail on desktop, the header **Tools** menu on narrow viewports, or the **Search** command palette (`Ctrl + K`). An optional 4-step **Quick tour** is also available strictly on demand from **Keyboard shortcuts (`?`)** or **Help** without writing to browser storage.

### Open a standalone environment schema

On `/open`, choose **Open local .env.schema**, select **Docker run** or
**Docker Compose**, then select one `.env.schema` file from your device. The
Browser does not infer a dialect, open a URL or read other files. Review the
dialect, import changes and manual inputs before editing. The workspace has no
publisher or revision and cannot be retained, shared, upgraded or saved as a
profile. Reopening the same file does not restore answers or consent.

A draft lets you continue editing with secrets deferred; it is not complete
output. To prepare and download a complete `.env`, allow secret entry and
restricted download for this workspace, prepare the file, then choose
**Download restricted .env**. Revoking consent clears secret inputs and
invalidates prepared output. A browser download is not a protected native save.

If you have a Configurator JSON or YAML project root that uses includes, build
the project using the native CLI’s `definition build` command and open the
resulting canonical JSON using the ordinary definition picker. The Browser
cannot follow includes, even if the sibling files are on the same device.

### Workspace Layout & Appearance

The interface uses a 5-tier OKLCH surface hierarchy (canvas, navigation chrome, form group cards, recessed input wells, and elevated popovers/drawers) with WCAG AA text contrast across all 8 presets and the Custom Theme (and AAA contrast with solid borders in High Contrast modes), plus crisp `18–20 px` native checkboxes centered inside `>= 44 px` touch targets. Global application navigation (**Choose a project**, **Open a local file or public link**, and **Help**, above the bottom-pinned **Local workspace** notice) sits in a collapsible, resizable Start drawer (`240–460 px`, default `256 px`) that automatically degrades to a dismissible overlay at `<= 1024 px` so tablet and narrow laptop screens preserve editing width. Active multi-section forms mount their own sticky, independently scrollable form section rail (`13–16 rem`) directly beside the **Configure** fields on desktop, so toggling **Menu** never hides form sections or interrupts editing. On narrower viewports (`<= 60 rem` / `960 px`), multi-section navigation collapses into a compact horizontal **multi-step progress stepper** (`Step X of N · Title`, color plus non-color state glyphs, a keyboard-dismissible **All steps ▾** jump menu, and a sticky bottom **Previous / Next / Review** bar) while phones (`< 48 rem`) compact topbar search into a single-row `44 × 44 px` icon button. Below `<= 760 px` or when keeping open docks side-by-side would squeeze active form controls below `420 px` (accounting for density padding and the active `80 px` labeled or `44 px` icon-only desktop utility rail), lower-priority drawers automatically degrade to dismissible overlays with a visible close control while preserving active answers. The top bar stays a compact frosted `64 px` header (`ResizeObserver`-tracked so scrolled headings stay visible below wrapped/zoomed headers) hosting a quick **Theme switcher** (8 ISLAMU Event presets and 5 modes: **System**, **Light**, **Dark**, **Light High Contrast**, and **Dark High Contrast**), the single canonical **Language** selector, and top-level **Settings**. Opening **Settings** during an active `/launch/{FamilyId}` session switches cleanly in place with a top-left **← Return to configuration** button while keeping active answers, drafts, and secret consent alive in memory; navigating away from `/launch/{FamilyId}` retains discard confirmation and synchronous invalidation. **Settings -> Appearance** also exposes the **Custom `Natural + Brand`** HSL color builder, 4-step density scale, **Toolbar labels** (**Show labels** default | **Icons only**), default naming mode, and **Automatic / LTR / RTL** direction control.

Opening a workspace first shows a localized preparation status before answer
controls are constructed. This pending view does not claim answer readiness or
show progress counts. Leaving or replacing it retires that startup; a late
completion cannot reopen the old workspace.
If the rendering helper cannot start, the workspace shows a preparation failure
with a **Retry** action. No answer controls open until the retry succeeds.
Scalar controls remain in the document while the browser can defer their
offscreen layout. Keyboard focus and browser search reveal those controls;
this does not change which answers are required or ready.

The workspace header presents a single compact row containing the definition title, slim readiness progress bar and **Needs attention** shortcut, quiet status announcement (keeping idle ready status screen-reader-only while surfacing real updates inline with zero layout shift), the three workflow stages (**Configure**, **Review**, and **Files**), an always-visible interactive **Secrets** posture chip (`Secrets locked` / `Secrets enabled`) paired directly with a one-click **Revoke** action whenever secrets are unlocked, a narrow-viewport **Tools** menu (`<= 60 rem`) for opening workspace utilities, and a right-aligned **Advanced** toggle button. Because secondary options and project source metadata stay progressively disclosed under **Advanced** by default and no launch banner or stacked accordions trail above or beneath the form, the persistent section navigation, layout switcher (**Section by section** vs. **All sections**), active section heading, and first editable settings lead the viewport while the form canvas (`52 rem` reading measure with Tier 2 group cards and hairline dividers) ends cleanly at section pagination above a quiet single-line local-custody status footer (`Local browser tab` · declared output count · `Privacy & limits`). In Humanized naming mode across both **Section by section** and **All sections** layouts, resting form rows stay scannable (label, minority **Required** / unit / deprecated badges, `?` help, `⋮` actions with **Copy wire key** / **Omit** / **Reset**, and the input); choice explanations render directly inside open dropdown options, and `?` Help / **Inspector** present plain-language privacy badges (inheriting ancestor secret sensitivity fail-closed) and type badges with WCAG 1.4.13 tooltips, prominent **Options**, and collapsed **Technical details** holding paths, wire keys, and output bindings. Inside **Configure**, the segmented layout switcher sits directly atop the form canvas aligned with the sticky section rail (retaining the active scrollspy section when switching back to **Section by section**), tracking your selected step or active scroll position in both layouts without losing answers. When a preparation check highlights incomplete or invalid required answers, an inline **Error summary** banner appears above the active fields so you can jump straight to each field (`F7` for the next blocking error, `F8` for the next missing required field, `F9` for the next unreviewed section). Required scalar settings display minority **Required** indicators and a 3 px inline-start semantic status stripe (without repetitive Optional/Not set clutter), and sections whose visible settings are all required show a concise **All fields required** notice on the section header instead. Opening **Advanced** reveals only genuine workspace overrides: the deployment recipe/component scope selector chip, **Output task** selector, experience/detail/density selectors, Humanized/Technical naming (`Ctrl + Shift + K`), **Undo**/**Redo** (`Ctrl + Z` / `Ctrl + Shift + Z`), keyboard shortcuts (`?`, including the optional **Quick tour**), and collapsible **Source and definition details**. Changing stages, layouts, sections or language preserves accepted answers, unfinished inputs, secret consent and the pinned definition; validation errors on optional settings still keep the progress indicator and export summary from claiming complete readiness (`IsReadyForExport`).

On desktop viewports (`> 60 rem` / `960 px`), a sticky trailing vertical **Workspace utilities** toolbar (`80 px` with stacked icon + visible localized label by default, collapsing to `44 px` when **Toolbar labels** is set to **Icons only**) operates across **Configure**, **Review**, and **Files** without switching you away from your current stage, opening one active resizable right-side utility panel (`300–620 px`, default `360 px`, unified sticky `48 px` drawer header, padded body, and pointer/keyboard resize handles mirroring automatically in RTL) at a time: **Inspector** (`F2`, showing focused field schema metadata or a **This workspace** overview when no field is focused), **Document (JSON)** (live Developer JSON / `.env` editing, prompting to Apply/Discard/Stay before closing unsaved changes), **Import** (compare or autofill from declared artifacts, shown when eligible artifacts exist), **Profiles** (portable encrypted profile vault with numbered step pills, retaining active worker custody across panel switches), and **Trust & Privacy** (explicit per-workspace secret consent card, hosted-code custody notice, secondary revoke control, and declared output/export limits). Switching utilities swaps cleanly without dropping panel width to zero, and closing a utility restores keyboard focus to the triggering control without scroll jumps. On narrow viewports (`<= 60 rem`), the header **Tools** menu provides the same five utilities in a dismissible modal overlay (`Escape` or unified close button to dismiss cleanly and restore focus). The search palette (`Ctrl + K`) also exposes direct quick actions to open **Document (JSON)**, **Import**, **Profiles**, and **Trust & Privacy**. Local Previous/Next actions move between sections; the final section leads to Review.
Authored optional tuning and secondary groups stay collapsed by default, while groups containing active validation errors open automatically so missing or malformed settings remain reachable. Required text and choice controls expose the same requirement to
assistive technology as their visible labels, including provider-dependent changes.
**Show optional settings** opens the section's optional controls in
one action; ordinary scalar answers do not need individual expansion.
Definitions without an authored presentation retain direct editing.
Closed choices use localized dropdowns with keyboard type-ahead and preserve
their exact typed values; ordinary booleans retain their explicit yes/no choice.
Masked closed choices offer declared replacements without revealing the current
selection. Selecting one replaces the answer; use the existing Omit or Reset
actions to remove an override. Secret replacements still require consent.
Secret consent stays inside the **Trust & Privacy** utility panel, separate from editor controls. Clicking the header **Secrets** chip, the footer **Privacy & limits** trigger, or a locked field's **Review workspace secret consent** action opens **Trust & Privacy** without enabling consent. Once enabled, a one-click **Revoke** button remains directly visible in the workspace header across **Configure**, **Review**, and **Files** (even when **Trust & Privacy** is closed or **Document (JSON)** is open).

Automated component and architecture tests verify DOM boundaries, custody isolation, and focus/docking invariants locally; full published Release/AOT browser checks (`Configurator.BrowserQualification`) and human assistive-technology (`NVDA`/`Orca`/`VoiceOver`) verification remain separate qualification gates.

Leaving **Files** hides its private preview and retires pending file actions, but
keeps the prepared bundle for a deliberate return. Editing, revoking consent,
clearing or replacing the workspace invalidates those files. Clearing or leaving
asks for confirmation only when supplied answers, explicit omissions, unfinished
inputs, a retained comparison or prepared files would be lost. An untouched
workspace does not need that extra decision. Cancel keeps the current work.

### Form Navigation & Journeys

Definitions can organize complex setup options into guided journeys:

- **Experience Selector:** Switch between authored journeys (e.g., *Recommended*, *Production*) or neutral *Configure*.
- **Detail Profiles:** Adjust visible complexity using **Detail in this profile** (*Follow experience*, *Essential*, *Standard*, or *All active*).
- **Batched Rendering:** Large sections load controls progressively in small batches to keep the browser responsive.
- **Error Visibility:** Missing required settings and active validation errors remain accessible regardless of the selected journey.

Ordinary editable settings in the chosen section open directly. You do not need
to click Configure for each value. Merely displaying a setting does not supply an
empty string, `false`, `null` or an empty container; values change only through
deliberate editing. Inactive settings and denied secrets remain unavailable.

### Form Controls & Container Management

Inputs dynamically adapt to their declared data types:

- **Typed Inputs:** Strings, invariant decimals, integers, booleans, and enum choices enforce strict schema validation.
- **Choice cards:** A closed choice that requests the `choice-cards` widget appears as a group of labelled cards, each with its title, explanation and a native radio button. Use the arrow keys or click a card to choose it; the selected card also shows a check mark, so selection never depends on color alone. Choosing a card can reveal dependent settings, but your focus stays on the card you chose.
- **Checkbox groups:** A list of unique closed choices that requests the `checkbox-group` widget appears as labelled checkboxes. Each checkbox adds or removes one value; the same value is never added twice. Private (masked) settings keep their standard masked control instead of either widget.
- **When corrections appear:** A setting revealed by another answer does not show an inline correction straight away. Its correction appears after you edit it or move focus away from it, or after you prepare files or jump to the next required setting. Readiness and the required count are always current, whether or not a hint is visible.
- **Object Containers:** Click **Supply container** to explicitly include an object, even if empty (`{}`). Click **Clear container** to omit it completely.
- **List Rows:** Use bounded row controls to add or remove list items. Removed rows are excluded from output bundles.
- **Explicit Omission:** Use **Actions for...** to explicitly omit a setting without affecting sibling fields. Empty strings (`""`) and `false` are valid supplied values distinct from omission.

### Continuous All-Sections Editing & Definition Explorer

Explorer field rows show whether an applicable, supplied value never,
conditionally, or always reaches declared output data. This is definition
metadata, not a prediction about current answers or prepared files.

- **All-Sections Continuous Mode:** Switch to **All sections** inside Configure to scan and edit all applicable sections in a single continuous vertical flow with the persistent left section rail acting as a live scrollspy outline, explicit per-section **Mark reviewed** toggles, and a **Show matches only** filter paired with the WAI-ARIA combobox appbar search (`Ctrl+K` or `/` outside editable inputs, with `ArrowDown`/`ArrowUp` and `Enter` option selection). Secret fields remain locked until workspace secret consent is explicitly enabled, and omitted optional or `DefaultText` fields remain omitted until explicitly edited. Switching to **Review** or **Files** navigates cleanly to that dedicated stage while keeping your active layout and unparsed edits intact.
- **Definition Explorer (`/explore/{FamilyId}`):** Inspect catalog definitions, revisions, sections, fields, validation constraints, and declared output tasks in a read-only Explorer from the catalog, Store project page, or Open menu before starting a configuration workspace or entering answers. Use the live metadata filter (`#explore-filter`), requirement/sensitivity chips (`All settings`, `Required`, `Secret`), and section jump outline to inspect large schemas cleanly (including a reset control on empty filter matches), with SHA-256 digests kept inside a collapsed **Source details** disclosure.

### Developer Editing

Open **Document (JSON)** from the trailing **Workspace utilities** rail, the narrow header **Tools** menu, or the **Search** command palette (`Ctrl + K`) to edit the accepted workspace directly alongside your active form. Switching into **Document (JSON)** focuses the editor heading. Developer supports editable-answer JSON and, when available, constrained **Environment** settings. Coverage identifies the editable public scope and excluded settings; this is not a complete private backup or a promise that an arbitrary existing output file can be imported.

Before opening the editor, deliberately enable the existing workspace consent
control. Anything typed or pasted is private, even in a public-scope document.
Accepted secrets are never prepopulated. Use masked Form controls for protected
settings. Declining consent leaves public coverage available without acquiring
source text.

Typing does not change accepted answers. Use **Parse and preview**, inspect the
value-free change summary and diagnostics, then choose **Apply**. Invalid,
unknown, protected or stale changes reject without partially applying the
document. Well-typed partial answers can be applied; missing required settings
remain Review work.

- **Editable-answer JSON** represents the captured public scope. Removing a
  represented answer resets it; explicit omissions remain deliberate suppression.
  Protected and excluded regions stay outside that operation.
- **Environment / Merge** changes supplied mapped keys and retains missing keys.
  **Replace represented scope** explicitly omits missing represented keys.
  Coverage is captured for the current configuration; changing activation or
  output settings requires a fresh scope. Empty supplied values are not missing
  keys. This is deliberately narrower than whole-file import.
- **Format** is explicit and does not Apply. It preserves valid typed meaning;
  Environment formatting can normalize line endings, quoting and comments.
  Invalid text remains available for correction.

You can cancel while the editor opens. Revocation or a workspace change prevents
obsolete text from opening.

The local editor provides syntax assistance, public-metadata completion, search,
diagnostics and bounded undo. History retains at most 100 undo groups within a
4 MiB logical source-plus-history budget. Older history can retire with a visible
notice; an edit that cannot fit is rejected, never silently truncated.
Open **Keyboard and formatting help** for the editing rules without pushing the
document behind an expanded explanation on small screens. Tab moves forward
without inserting indentation; an open completion list adds one focus stop before
the next Tab leaves the editor.
**Cancel editing** retires pending source and history without undoing accepted
answers. Focus moves to the recovery notice; Tab reaches **Open current workspace
source** to start again.
**Parse and preview** acknowledges the request before processing the document,
while **Cancel editing** remains available. Canceled or changed text cannot
publish an obsolete preview.
**Apply** also acknowledges the request before committing. Canceling or editing
during that opening step leaves the accepted answers unchanged.
The editor follows the selected appearance, including syntax, gutter and caret
colors.

Pending text requires **Apply**, **Discard** or **Stay** before changing the
editing mode, representation or output, following a correction, or navigating
within the app. Language and appearance preferences do not discard it. Apply
preserves the current text and history; it does not silently format the source.
Leaving a workspace with changes opens an in-app confirmation in the workspace
language. **Cancel** or Escape keeps the workspace; **Discard** permits the
requested change. Closing or reloading the browser uses its own exit warning.
Revocation, clearing, replacement and disposal retire the private editor,
history, pending transfers and diagnostics. Browser/runtime strings cannot be
promised physical erasure.
Leaving the page also retires the editor; browser Back does not restore an
abandoned private workspace. Reopening starts a fresh workspace, including a
new consent decision, rather than recovering pending text from browser storage.

### Finding and Filtering Settings

Quickly locate specific questions using the built-in search palette:

- **Keyboard Shortcut:** Press `Ctrl + K` or `Cmd + K` (or tap **Search settings** on mobile) to open search.
- **Search Queries:** Searches match question titles, field IDs, concepts, and authored guidance.
- **Results first:** Matching settings precede the optional search-filter disclosure. Search remains above the workspace controls on narrow screens; Escape returns to the search entry.
- **Faceted Filters:** Filter settings by section, requirement, applicability, completion status, and sensitivity.
- **Direct Navigation:** Selecting a search result navigates directly to the question and brings it into focus.

Large sections appear in smaller batches. A jump makes its destination
available first and keeps the currently focused control visible after the
remaining settings load. The loading indicator stays active while the section
is still being discovered and through its final display update. If you move
to another control, focus does not jump
back. The loading indicator describes controls appearing; it does not mean
your answers are ready for preparation.

### Review and Diagnostics

**Review** distinguishes settings that block preparation, unresolved secrets that
permit only a draft, and answers ready for complete preparation. Its summary
counts required answers, optional settings without a value and deferred secrets.
It does not display private answer values.

- **Active Corrections:** Displays validation errors before output decisions, with direct links to jump to the affected field. Files uses the same corrections when preparation fails.
- **Relationship corrections:** When a definition rule connects several settings (for example, "choose a mode when this option is enabled"), the Configure error summary shows the rule's localized title and message once, followed by a link to every setting the rule names. Each affected setting is also marked invalid and repeats the message inline. Advisory (warning) rules appear only when you ask for the full summary and never block preparation.
- **Deployment Scope Summary:** When a definition declares deployment recipes and scopes, the Review summary (`[data-review-scope]`) displays the active recipe, scope, and eligible output filenames before preparation.
- **Configuration Inventory:** Inspect active settings, filter by provenance **Origin** (`All`, `Explicit`, `Generated`, `Defaulted`, `Imported`), inspect authored-default origins, supplied/omitted states, deferred secrets and declared output bindings, and click any active row to jump straight back to that setting in Configure while retaining your selected Configure layout.
- **Output Inspection & Delivery Boundaries:** Review (`1. Review values -> 2. Prepare files -> 3. Download or copy`) lets you inspect the selected task's declared filenames, formats and restart guidance. In **Files**, prepared artifacts distinguish `complete`, `deferred` (drafts with `[data-deferred-secret-summary]` and per-field completion coordinates `[data-completion-field]`), and `invalidated` (`[data-files-invalidated]` when subsequent edits or consent changes retire a previous bundle), display a single consolidated custody and download boundary disclosure (`[data-custody-disclosure]` and `[data-download-custody-note]`, without repeating footer notices across multi-file cards), and offer per-file retry (`[data-action="retry-file-export"]`) if a clipboard or download action fails.

When ready, prepare complete files directly from the summary. If only secrets
remain unresolved, the summary offers a clearly incomplete draft instead.
Ordinary missing or malformed values must be corrected; a draft never converts
those errors into success. Correction actions return to the actual input, and
**Return to Review** preserves answers and consent.

### Secret Consent & Secret-Deferred Drafts

> [!IMPORTANT]
> **Secret Consent Policy:**
> Secret entry is disabled by default for every new workspace. You choose between two secure workflows:
> - **Secret-Deferred Draft:** Keep secret entry disabled. Configurator produces a draft file with clear placeholders marking where secrets must be supplied locally after export.
> - **Explicit Consent:** Voluntarily enable secret entry for this workspace. Inputs are masked, and password manager autofill is supported. Revoking consent synchronously denies further secret access, removes secret answers and retained comparisons, and invalidates staged outputs. Owned byte buffers are cleared; managed strings and browser/runtime copies cannot be guaranteed physically erased. Exported files, clipboard contents and password-manager storage remain outside workspace clearing.

### Portable saved profiles

Before answer entry, the published app prepares the reviewed profile worker host,
runtime and crypto files in its public offline cache. Profile operations load
those immutable app files from that cache, including when hosted under a subpath.
An incomplete cache prevents readiness; there is no runtime network fallback.
This preparation does not cache saved profiles or activate updates over a live
workspace.

Open **Portable saved profiles** inside the workspace. A stripped comparison
file can be opened or downloaded without secret consent. It contains public
values and structural metadata, never recoverable protected values or private
dynamic keys. Public values may still disclose information about your setup.
Protected equality is unavailable without its independently protected key;
missing historical schema also limits structural comparison.

For an encrypted `.cfgvault`, enable secret entry, choose the file, enter its
passphrase (with explicit **Show / Hide** passphrase toggles that re-mask automatically
on workspace edits or consent changes) and select one recipient index. Opening follows
three clear steps (**1. Lock / Unlock -> 2. Review / Diff -> 3. Download / Copy**) and
deliberately replaces editable answers with a public projection. Both encrypted modes
initially keep retained values inside the dedicated worker; the ordinary form, undo,
preview and clipboard do not receive them. Browser never consults an OS keyring or
tries alternative recipients automatically. A native vault's portable recipient may
be at index 1 when index 0 belongs to the device.

Technical cryptographic parameters (`JWE`, `A256GCM`, `PBES2-HS512+A256KW`,
`600000` iterations) and permanent key-custody reminders stay available inside a
collapsed **Technical encryption details** disclosure (`<details data-vault-crypto-details>`).
Unsupported profiles are rejected, with no alternative algorithm or adjustable cost setting.

Review the value-free upgrade findings. To change a retained field, choose
**Replace retained field**, then confirm retirement. The worker permanently
retires the whole field before ordinary editing is enabled, including when the
replacement is invalid or later undone. Enter the new value in the regular
form. **Prepare and download private target file** revalidates the retained
values and replacements together, then deliberately downloads the declared
artifact without an ordinary preview or clipboard route. Browser downloads
do not guarantee native owner-only permissions or target acceptance.

An inspectable profile additionally offers an explicit disclosure confirmation
and **Inspect in ordinary form**. This replaces the current editable projection
with the profile's complete answers, ends worker custody and enables the normal
consented editing, preview and copy flows. Import-and-upgrade-only profiles
never offer inspection. A stripped profile cannot establish ordinary complete
readiness, even after cancellation or consent revocation; reopen it for private
composition, deliberately inspect an inspectable profile, or start fresh.

**Download a new encrypted snapshot** uses confirmed passphrases of at least
15 Unicode characters and at most 1024 UTF-8 bytes. An optional different
recovery passphrase supplies an independent recipient. Existing profiles keep
their protection mode. A new snapshot does not revoke old copies or rotate
the target application's credentials.

After saving, choose the exact downloaded copy under **Verify the saved
snapshot** and enter one portable passphrase. A fresh worker verifies its
identity and ciphertext digest against the independently held save reference,
without revealing or adopting answers. Recovery stays configured-but-unverified
until that check succeeds. Recipient labels and the presence of a recovery slot
do not prove it works; verification covers only that snapshot and recipient.
Keep the passphrase separately and retain keys needed by older copies. If all
recipients are lost, reinstalling the app or contacting support cannot recover
the vault. Uninstall or reset does not guarantee preservation of files or keys.

Edits close private output and invalidate pending operations. Cancel, revoke,
workspace replacement and disposal retire the owned worker and reject late
results. Application-owned input buffers are cleared after use; managed
strings, interop copies and browser memory have no guaranteed physical-erasure
contract. No profile, answer, passphrase or artifact is stored automatically,
sent over the network, or placed in a public asset/definition cache.

### Generate and inspect local secrets

After enabling secret entry, fields with an admitted local generation recipe
offer **Generate** or **Regenerate**. Generation runs locally and keeps the result
masked. **Show**, **Hide**, and **Copy** are deliberate actions; generation never
copies or downloads a value automatically. Clipboard failure preserves the field
so you can retry. Editing or revoking consent resets reveal state.
For multiline PEM private keys, use **Show** to enter or edit the complete text;
**Hide** restores the read-only masked view. The revealed multiline editor stays
open while you type so line breaks and incomplete drafts remain correctable.

Secret requirements appear beside the field. Invalid text stays editable and
shared validation explains unmet rules after interaction. These checks establish
local format and policy conformance, not target acceptance or issuer authority.

Hash and digest recipes can take temporary input or generate a separate original
password. The encoded result goes into the field. The original password has its
own masked surface: copy it before dismissing it, leaving Configure, or editing the workspace. It is
not included in ordinary prepared artifacts. Workspace clearing cannot retract
copies already placed on the system clipboard.

### Importing Existing Configuration

Use an ordinary local `.json`, `.yaml`, or `.env` export with the currently
selected definition. No old definition, upload or target connection is needed.

Comparison guidance, finding severity and schema explanations use the workspace's
English or Arabic interface language. Definition-authored titles and machine
diagnostic codes retain their own identities when you switch language.

1. Start the local workspace and accept its custody acknowledgment. Enable
   **secret entry for this workspace** before choosing any configuration file,
   even with a public-only definition: unknown or obsolete content may contain
   secrets. Declined consent prevents reading, including malformed files.
2. Under **Start from an existing configuration**, the purpose defaults to
   **Fill fields** and the current output's format is selected when unambiguous.
   Choose a format when needed. Select **Compare with this definition** for a
   read-only assessment instead. The capability
   summary distinguishes supported inspection from strict autofill. The local
   input limit is **1 MiB**.
   Wide direct-key Environment mappings use the same bounded inspection rules;
   unsupported or overlapping mappings remain refusals, not best-effort imports.
3. Inspect **Imported file comparison**. Execution, compatibility, assessed
   coverage, finding-inventory completion and file-level autofill eligibility
   are separate facts. A stopped inventory reports a lower bound, not an exact
   total. Missing required or invalid supplied settings have both error color
   and severity text; they do not mark current workspace answers invalid.
4. Use **Explain schema** for declared guidance. Imported row ordinals and
   dynamic names never select current workspace rows or map entries.
5. Choose **Fill fields from comparison** deliberately, or select **Fill fields**
   before choosing a file. The shared form rechecks consent, current revision
   and conflicts, then applies all eligible recovered answers in one change.

If the local comparison helper fails, current answers remain in place. Use the
recovery action to return to the import controls and choose the file again.

Comparison does not change answers, valid or invalid drafts, origins, omissions
or prepared output. It assesses represented file content, not historical renames,
release provenance, live deployment state or target acceptance. Unrepresented
settings are unassessed, not assumed supplied by initialization.

File-level eligibility is distinct from permission to fill the current
workspace. Explicit answers, omissions and pending drafts may refuse adoption;
untouched initialization may be replaced. Unknown content, invalid values or
structural output changes never produce a best-effort merge. Repair a
**separate copy** under operator review and choose it again; preserve the source
file. If current answers conflict, deliberately clear/reset the affected inputs
before re-importing.

Cancel, clear comparison, purpose/artifact changes, edits, consent revocation,
workspace replacement, navigation and disposal retire old comparison authority.
An empty answer form with a retained comparison still has private workspace
custody and requires the normal discard confirmation. Files and reports remain
local and transient, absent from public caches, storage, worker messages and
network requests.

### Exporting & Downloading Files

Once answers are validated, choose **Prepare complete configuration** or **Prepare draft**:

- **Browser Custody Notice:** Files clearly notes that accepted answers remain transient inside browser memory, nothing is saved to disk or transmitted externally, and secrets are omitted unless explicitly included in a prepared download/copy action.
- **Hidden Staging:** Output is not inserted into the private preview until you deliberately choose **Reveal**. **Hide** clears that preview again. The file's visibility notice follows the preview state in English and Arabic; revealing it does not make the output public.
- **Export Actions:** Use **Copy** to copy contents to the clipboard, or **Download** to trigger a browser file download via short-lived Blob URLs.
- **File-local Recovery:** Copy or download feedback belongs to its file. If clipboard access fails, **Download** remains immediately available; no answer or artifact contents appear in the error.
- **Preparation Recovery:** Failed preparation preserves your answers and invalid drafts while retiring previous prepared files. Use the displayed correction to return to the affected field, then prepare again.
- **Filename Verification:** Verify downloaded filenames before deployment. Some browsers normalize special filenames (for example, downloading `.env` as `env.txt`). Rename the downloaded file if required.

---

## Offline Work & PWA Support

> [!TIP]
> **Full Offline Capability:**
> Once the Progressive Web App (PWA) shell and public definition metadata are cached, you can disconnect from the internet and complete configurations entirely offline.

To prepare for offline work:
1. Open the definition online and verify its details. If offline app preparation did not finish on initial load (for example, due to a transient network outage or browser cache eviction), use **Retry offline preparation** on `/open` while no workspace is active.
2. Confirm the prompt stating the definition is safe for public metadata caching, then select **Retain definition for offline use**.
3. Once cached, the definition appears under **Retained public definitions** on `/open` with the current capacity counter (`X / 8`).
4. Up to 8 public definitions (up to 4 MiB each, within the registry's `32 MiB` active canonical-byte budget) can be retained. If all 8 slots are occupied, Configurator distinguishes the capacity limit from unavailable browser storage; remove any individual retained definition outside an active workspace to free a slot (keyboard focus moves deterministically to the next item, previous item, or the local file control). Reopening offline creates a clean workspace; answers are never stored in browser caches, and previously admitted revision-conflict pins remain enforced even after removal.

---

## Self-Hosting & Deployment

The optional .NET static Host denies framing (`frame-ancestors 'none'`) and serves
only its admitted public asset inventory with known content types. Adding a file
to the webroot does not make it HTTP-accessible. It accepts `GET`/`HEAD` on
admitted assets, `/healthz` (`200 OK`, `application/json`, `Cache-Control: no-store`),
and the eight SPA navigation routes (`/`, `/open`, `/help`, `/settings`,
`/settings/{section}`, `/store/{slug}`, `/launch/{id}`, and `/explore/{id}`, each
requiring extensionless segments so missing `.js`/`.wasm` requests return `404`);
other methods return `405`. The Host enables Brotli and Gzip response compression
for both HTTP and HTTPS (`EnableForHttps = true`) across admitted public MIME
types including `application/wasm` and `application/manifest+json` — safe against
BREACH because every response is identical public static content with zero
cookies, authentication, or reflected user input — and emits `Vary: Accept-Encoding`
to cooperate cleanly with reverse proxies such as Coolify/Traefik. The
[packaging contract](../internal/PACKAGING.md#browser-container) describes the
container and qualification limits.

### Building Static Assets

Build the standalone static package using the repository-pinned .NET SDK:

```bash
# Install WebAssembly build tools once
dotnet workload install wasm-tools

# Publish static distribution
dotnet msbuild eng/configurator/Configurator.Release.proj \
  -target:PublishConfiguratorBrowser -property:Configuration=Release
```

Serve the resulting `artifacts/configurator/browser/wwwroot/` directory using any standard web server (Nginx, Caddy, Cloudflare Pages, S3). Ensure:

- HTTPS is enabled in production.
- Proper MIME types for `.wasm` (`application/wasm`) and `.json` are served.
- Single-page application (SPA) fallback redirects unknown routes to `index.html`.

Keep the published directory layout intact: interop modules are under `js/`,
while `pwa-lifecycle.js` and the service worker remain at the application root.
Missing asset requests must return an error rather than the SPA fallback.

### Docker Container

The Browser project includes a multi-stage `Dockerfile` serving static assets via an unprivileged .NET static server:

Build from the repository root so the image can verify the reviewed editor
assets and include the application's English and Arabic resources. The build
context allowlist excludes local answers, environment files and task artifacts.

```bash
# Build the container image from the repository root
docker build -f src/Configurator.Browser/Dockerfile -t islamu-configurator-browser .

# Run with hardened security flags
docker run --rm --read-only --tmpfs /tmp:rw,noexec,nosuid,size=16m \
  --cap-drop ALL --security-opt no-new-privileges \
  -p 127.0.0.1:8080:8080 islamu-configurator-browser
```

The container builds and serves one static Browser distribution with the bundled Definition Store already embedded, and ships a shell-free Docker `HEALTHCHECK` (`dotnet Configurator.Browser.Host.dll --healthcheck`) that probes only loopback `/healthz` (respecting `ASPNETCORE_HTTP_PORTS`, default `8080`) without installing `curl` or `wget`. **This image does not include the planned connected host.** A future connected image will be separately named and qualified; setting an environment variable or deploying this static image with Coolify will not enable SecretKit, vault or Coolify target operations. Its local WebAssembly editor will remain the same, while an operator-owned connector API will require explicit authentication, target allowlists and additional security qualification. See the [connected-host decision](../internal/adr/ADR-self-hosted-connected-browser-and-public-static-boundary.md).

### Deploying with Coolify

Deploy Configurator Browser as a Docker service in Coolify with these settings:

| Setting | Recommended Value |
| --- | --- |
| **Build Pack** | Dockerfile |
| **Base Directory** | `/` |
| **Dockerfile Location** | `/src/Configurator.Browser/Dockerfile` |
| **Docker Build Stage** | *(Leave empty to use final runtime stage)* |
| **Exposed Ports** | `8080` |
| **Healthcheck Path** | `/healthz` (or rely on the built-in `HEALTHCHECK`) |
| **Port Mappings** | *(Leave empty for automatic Coolify reverse proxy)* |
| **Domain & HTTPS** | Configure your custom domain in Coolify |

For advanced integration details, see the [launch integration guide](launch-integration.md) and [packaging guide](packaging.md).
