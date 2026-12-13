# Desktop Configuration App

Configurator Desktop is an offline graphical application built with Avalonia UI.
It guides operators through local configuration and prepares candidate files
(`.env`, JSON, YAML) according to an admitted definition. The target application
independently validates, authorizes and applies them.

Use the [support index](../internal/STATUS.md) to distinguish packaged targets
from actual-host and protected-save evidence.

Everything runs locally on your workstation. The desktop client has zero
background telemetry, requires no target application credentials, and performs
outbound HTTPS requests only when you explicitly enter a public HTTPS
definition URL and choose **Fetch** on the **Open** screen.

> [!NOTE]
> **Development build:** Desktop uses SukiUI for appearance in the current
> source checkout. This refresh has not shipped. Offline security, secret
> custody and protected file output are unchanged.

---

## Installation & Launch

On **Open**, choose **Open schema for Docker run** or **Open schema for Compose**
to select one standalone `.env.schema` offline. Do not select a `.env` values
file. Build projects with includes in the native authoring tools first.

Enter answers and prepare the output in **Review**. Protected save creates a
new `.env` and never overwrites an existing file. Local schema sessions have no
shareable identity or saved profiles. If you confirm discarding edited answers
to open a replacement, a refused replacement does not restore the old session.

On x86_64 Arch Linux, install the native [pacman development package](packaging.md#3-arch-linux-pacman-package). It provides the `islamu-configurator-desktop` binary and desktop application launcher for X11 and Wayland sessions without requiring an external .NET runtime.

To launch from a local source repository:

```bash
export TMPDIR="$HOME/.cache/agent-tmp"
dotnet run --project src/Configurator.Desktop/Configurator.Desktop.csproj \
  --configuration Release -- /path/to/setup.json /path/to/output-directory
```

Command-line arguments are optional:
- **No arguments:** **Open** organizes definition intake into three tiers:
  1. **Catalog (Offline Bundled Store):** Filter the built-in public catalog by name, description, or tags and select **Configure** to load a vetted definition immediately offline.
  2. **Local File:** Click **Choose definition…** to open Avalonia's managed cross-platform file picker, or enter a local `.json` / `.yaml` path and click **Load definition** (4 MiB limit).
  3. **Public HTTPS Link:** Paste a credential-free public `https://` URL (no query, fragment, userinfo, redirects, localhost, or private IP targets) and click **Fetch** to admit a definition without disturbing active workspace answers.
     Desktop allows up to 15 seconds and 4 MiB. It refuses a host if any resolved
     address is private or reserved. A reply that arrives after you replace the
     workspace cannot change the new one.
- **One argument:** Automatically loads the specified local definition file on launch.
- **Two arguments:** Loads the local definition and sets the target output directory.

If startup loading stops because of an internal error, the window stays open
and you can open a definition manually.

On **Open**, choose **Start fresh**, **Use an existing configuration**, or
**Open a saved profile**. The first two choices focus definition selection;
after the definition loads, **Use an existing configuration** opens the import
task without reading a file. **Open a saved profile** expands the profile task
and focuses its directory control.

Open displays the loaded definition's title, application ID, publisher, family
UUID, revision and SHA-256 digest pin. Changing the file on disk does not alter
the running workspace; load it again to explicitly admit an updated revision.

Dismissing a picker preserves your current answers and preparation. Unavailable
pickers and remote locations produce separate guidance. A selection that finishes
after cancellation or workspace replacement cannot change the new workspace.

---

## Desktop GUI Layout

The fixed stage rail shows **Open** and **Settings** at startup. **Configure**
and **Review outputs** appear when a configuration is loaded. The active
stage uses a highlighted label and icon without moving the icon.

On Linux, Desktop uses native Wayland when available and otherwise uses X11.
The title-bar **Maximize** button uses the compositor’s normal maximize
behavior, which is distinct from full-screen mode.
**Open** admits definitions from Store cards, local files, or public HTTPS links.
Each Store card gives the application ID its own line and keeps the full ID
in **Project details** alongside attribution, outputs, and digests. Choose
**Configure** to use the definition or **Explore schema** to inspect it first.
Each displayed field shows whether an applicable, supplied value never,
conditionally, or always reaches declared output data. This describes the
definition, not current answers or a prepared file.
Workspace validation actions belong to **Configure**, not **Open**.
Configure's bottom bar keeps its actions visible when the feedback below
them needs to scroll. When status details overflow, use Tab to focus them
and Page Up or Page Down to scroll without moving the workspace.
To import an existing configuration or open a saved profile, first choose the
matching definition. A failed load leaves your current workspace in place.
Switching away from unsaved changes requires confirmation.
When the profile list contains an encrypted saved revision, **Configure tools**
also offers **Open a saved profile**. It takes you to Open without replacing
your current workspace.
In **Configure**, open **Configure tools** to switch between **Section by section** and **All sections**, open the document or Inspector, change naming, or use edit history. Both layouts edit the same live workspace. The resizable **Start section rail** supports dragging or keyboard arrows (`240–460` logical units, default `310`). The diagnostics dock is also resizable (`300–620` units, default `360`) and becomes an overlay when there is not enough space. Use `F7` for the next issue, `F8` for the next required setting, `F9` for the next unreviewed section, or `Ctrl+K` to find a setting or command. The Inspector shows schema metadata, not supplied answers or secrets.
The required-work summary shows ready and total required counts from the
current selected scope, placing Field #1 directly above the fold at `960×800`. Switching layouts or pages does not create a second answer set.
Jumping to a field resets the section filter to **All sections** only if
the current filter would exclude that field's section.
The section rail's status badge lists missing required and invalid counts
when a section has either kind of issue. Marking a section reviewed does not
clear those counts.
Window text scaling also reaches section summaries, unified All-sections rows, field help and
Inspector details; those controls follow the application's text size setting.
Diagnostics offers separate **Inspector**, **Document (JSON)**, and **Diff**
tabs. Previewing switches to **Diff** without applying changes. Closing
diagnostics and reopening it preserves an unapplied document draft.
On a narrow window, diagnostics temporarily replaces the workspace header
and action bar to give the active pane more room. Close diagnostics to return
to those controls.
In nested fields, use **Group contents** to expand or collapse child editors.
The group title, help, and field actions stay visible when it is collapsed.
**Review outputs** separates step **1. Review & prepare outputs** from step **2. Deliberate create-only save**.
Use **Discard prepared outputs** to retire an unused preparation without
changing answers or files. During Prepare or Save, **Request cancellation**
does not undo a file that was already created. Check **Publication facts**
for the outcome.
Use the current status and publication facts to check the save outcome. A new
status dismisses earlier notifications, so a validation success does not
remain on screen alongside a later save conflict.
**Settings** provides a dedicated left-sidebar workspace organized into sections
(**Appearance**, **Language & Locale**, **Keyboard & Shortcuts**, and
**Privacy & Host**). Use **Configure** in the stage rail to return without
discarding active answers or secret consent.
The header and **Settings → Appearance** share **System**, **Light**, and
**Dark** modes and four built-in accents. The header also has the definition
locale selector. The top header stays fixed while only the active stage body
scrolls.
Changing stages does not collect another copy of your answers or discard
unfinished numeric text. Validation and missing counts cover the whole active
configuration, including fields on other pages.

Sections with more than 50 root editors have explicit Previous/Next pages.
Paging changes the displayed editors while the workspace retains their drafts
and identities. Definitions whose root is a map or a variant have a neutral
Configure section so their recursive editor remains reachable.

Small windows (`< 900` logical units) collapse the responsive `SplitView` rail into an overlay drawer behind **Sections**, expose a compact section selector, and show the **Tabbed End dock** (**Inspector** / **Document**) as an overlay sheet when opened. Wider workspaces (`>= 900` logical units with `>= 420` center units) dock both the resizable `240–460`-unit Start section rail and `300–620`-unit **End dock** (`Inspector` | `Document`), while the active workspace body scrolls independently within its reading container (`<= 800` units in Section-by-section mode, or `Grid` `*`-row virtualized bounds in All-sections mode). Resizing rearranges the existing editing surface rather than
replacing an in-progress text input.

**System** follows the host's light or dark preference. Appearance and accent
choices reset on restart and never alter answers or prepared output. Desktop
no longer offers custom palettes, high-contrast modes, density presets, or
manual layout direction. Use the [Browser client](browser.md) if you need
its high-contrast, density, or direction options.

---

## Output tasks and reviewed value reuse

Definitions with several output tasks expose an **Output task** selector in
Configure. It selects the configuration task; **Choose folder** in Review
outputs still selects the local destination directory.

After a verified native save, Review outputs shows task progress and any
authored next tasks. A partial bundle records only the files whose installation
was verified. Physical receipts separately retain failed, unverified and unknown
outcomes, even if answers changed or another definition replaced the workspace.
**Publication facts** shows the active or most recent attempt. Once a new
attempt takes its place, find the older receipt under **Previous publication
attempts**.
A single task or simultaneous outputs do not create companion-task prompts.

Choosing a task with reusable values opens a checklist before changing answers.
Existing destination values, including omissions and unfinished input, start
unchecked. Select an overwrite explicitly, then choose **Apply and switch**.
**Switch without copying** preserves independent values; **Cancel** preserves
the current task. A field's linked suggestion opens the same review for inline
adoption. Private previews stay masked. Editing, cancellation, private-state
clearing or workspace replacement retires the review; review the current values
again before applying. Copied values remain independently editable.

Controls follow the workspace's English or Arabic locale and direction. Status
updates do not move focus; deliberate task navigation reveals the destination.
These preparation and save facts do not establish target application acceptance.

## Keyboard Shortcuts

Navigate quickly using native keyboard controls:

| Shortcut | Action |
| --- | --- |
| `Tab` | Move focus forward to the next field, control, or button |
| `Shift + Tab` | Move focus backward to the previous field, control, or button |
| `Ctrl + O` | Focus the definition file path input |
| `Ctrl + K` | Open the **Find / Commands** discovery popover (`DiscoveryOverlay`) |
| `Ctrl + Shift + E` | Toggle the docked **Document** (`JSON` / `.env`) tab inside the End dock |
| `F2` | Toggle the metadata-only **Inspector** tab inside the End dock |
| `F7` | Jump to the next validation error and open the **Error summary** banner |
| `F8` | Jump to the next missing required or actionable setting |
| `F9` | Jump to the next unreviewed section and focus its first setting |
| `Ctrl + Enter` | Open Review and prepare the selected outputs; saving remains separate |
| `Escape` | Dismiss popups, Project details dialog, discovery popover, or the End dock Document tab first; otherwise cancel work or discard preparation |
| Splitter `←` / `→` / `Home` | Resize focused Start or End dock splitters (inverting naturally in RTL) or reset to default width (`310` / `360`) |
| `Alt + <Letter>` | Activate button matching the underlined access key |
| Text direction | Follows the definition locale where supported; file paths remain left-to-right |

On macOS the application uses the platform's Command modifier for Open and
Prepare. Focused editors and native popups receive keyboard input first.
Preparation shortcuts never save files.

---

## Configuration & Form Editing

Choice cards show one credential or configuration option at a time as a native
radio group, with explanations alongside the choices. Checkbox groups add or
remove distinct choices without exposing an array-row editor. Settings the
definition marks as protected still use masked editors. Relationship feedback
appears next to the affected controls; advisories do not prevent preparation.

### Deployment recipe and component scope

Definitions that declare deployment choices show a **Deployment recipe and
component scope** picker before the fields. Each choice names a compatible
recipe and scope; selecting it changes both answers together. Event starts
with Standalone and all applicable components. Separate images and Compose
can offer API-only or Blazor-only configuration.

Readiness and available output destinations follow the selected scope. Choosing
a subset of files within an incomplete all-component scope does not bypass its
remaining requirements. Changing scope keeps inactive answers in the local
workspace for switching back, removes ineligible destinations and retires
prepared output and pending imports. Prepare again after the change. A completed
native save retains its publication receipt; it cannot be recalled by changing
scope. Component configuration does not establish a complete deployment or
target acceptance.

### Form Controls

Fields dynamically render native controls matching their admitted types:
- **Strings and Numbers:** Ordinary text inputs validating invariant decimal formatting.
- **Booleans:** A choice control distinguishes **Not supplied**, **Yes**, and **No**. Explicit null remains a separate action when the definition permits it.
- **Enums:** Dropdown choices retain their declared ordinal and exact JSON type/value. Labels are display metadata, not identity: two choices with the same localized label remain distinct, and an empty-string choice is not **Not supplied**. When provided, choice explanations appear beside radio options or below the closed dropdown for the selected option.
- **Protected Secrets:** Password-masked controls. Protected booleans and enums use masked inputs instead of open dropdowns to avoid leaking values.

### Find settings and correct errors

**Find settings** searches admitted titles, descriptions, schema metadata and
public facets, and includes filter chips (**All**, **Issues**, **Missing required**, **Modified**, **Deferred secrets**) plus a **`Ctrl+K` Workspace commands** palette for quick stage/view navigation. It never indexes answers, secrets, private map entry names or
prepared file content. Queries accept at most 256 characters and 16 terms;
limit feedback leaves the accepted search unchanged. Results show a total,
active/inactive status and pages of 25. Include inactive settings explicitly
when needed. Selecting an inactive result explains its applicability without
changing its controlling answers.

Search navigation does not supply an absent container or choose a private
collection entry. A correction from validation uses its current revision and
editor identity to reveal the section, root page and collection ancestors
before requesting focus. A retired correction cannot target a replacement row.

Untouched required fields show their required status and contribute to global
missing counts. Inline correction guidance appears after an edit is blurred
or after validation/preparation is requested. These display choices never
weaken readiness or remove invalid drafts.

Lists and maps display at most 25 immediate rows per page. Nested collections
stay closed until opened; changing pages preserves surviving row identities
and unfinished numeric text. Secondary omission, suggestion, reset, null and
removal actions live in each field's **Actions** menu. **Supply** remains a
distinct deliberate operation for absent containers.

Invalid numeric text stays in the field when you leave it, so you can return
and correct it. Review blocks preparation rather than silently reverting to
the last valid number.

### Secret Generation and Deliberate Copy

PEM private-key fields accept multiple lines, preserving the original key envelope
when pasted or copied. Visibility remains a deliberate Show/Hide action.

For a field with an admitted local generation recipe, choose **Generate** to
create a value immediately using its declared policy, or **Generator options…**
to open the modal configurator (choosing character length or byte length within
schema bounds, allowed character classes, and excluded characters with live
`128`-bit entropy evaluation and an explicit preview before applying). **Regenerate**
deliberately replaces the current value. Existing or issuer-supplied credentials
remain manual input; Configurator does not contact the issuer or prove that a
target accepts a key.

The generator opens in a separate window owned by the active Desktop
workspace. Closing it, pressing Escape, or cancelling discards the uncommitted
preview. Only **Apply** writes the preview into the selected field. This is a
workspace custody boundary, not a guarantee about process-wide memory.

Secret fields start masked. **Show/Hide** changes visibility, and editing or
closing the workspace hides the value again. **Copy value** deliberately sends
the value to the native clipboard. A clipboard failure leaves the answer
intact; clipboard history is outside the workspace's custody.

Hash and digest recipes that require input provide a separate masked input.
When a recipe generates an original password, its transient result has separate
Show/Hide and Copy actions, distinct from copying the final hash. Save or copy
that original credential deliberately before dismissing the result; it is not
silently included in ordinary output artifacts. Inline rule feedback explains
corrections without echoing a secret, and invalid drafts remain editable.

### Presence, Initialization and Suggestions

Available actions follow the current field state. Readonly or inactive fields
do not offer null or suggestions. Ordinary correction guidance includes the
definition's limits and public choices in the selected language, without
repeating the entered answer. Protected fields and their containers withhold
suggestions and choice disclosure.

These actions have different effects:

- **Set null:** Available for nullable fields; supplies a present JSON `null`, not an absent value.
- **Clear / Not supplied:** Explicitly omits the setting and suppresses its `initialValue`. Empty strings (`""`), false, zero and empty containers are supplied values, not omission. For a string list item, **Clear** retains an empty-string row; use **Remove item** to delete it.
- **Reset:** Removes the supplied override and explicit omission so eligible `x-configurator.initialValue` initialization can apply again. It does not promise a value where no initialization is declared.
- **Apply suggestion:** Deliberately adopts `x-configurator.suggestedValue`; a suggestion never fills answers automatically. Suggestion actions are withheld for protected fields or containers with protected descendants.

The configuration root is always present, so its **Clear** action is disabled.
Root maps and root branches use the same typed controls described below.
Array rows use **Remove item** rather than omission or field reset.

Standard JSON Schema `default` is descriptive only and is never inserted.
Initialization is resolved by the shared engine, including eligible children of
present containers; it does not create absent containers merely because their
children are required or initialized.

### Container Management

Structured configuration objects and lists provide explicit lifecycle controls:

- **Objects:** Click **Supply** to include an object container, even if empty (`{}`). Browsing empty child fields does not create the object. Click **Clear** to omit the container completely.
- **Lists:** Click **Add item** to append a new item row; click **Remove item** to delete the selected row.
- **Typed Maps:** Enter a literal key, then choose **Add entry**; **Remove entry** deletes that key and its value. Keys are exact and case-sensitive: dots, slashes and numeric-looking names are not navigation syntax. Duplicate keys, invalid bounded paths and additions beyond the declared `maxProperties` (or the engine's mapping ceiling) are blocked. Declared `minProperties` and value constraints still govern validation, so removing an entry can leave a correction to make. Surviving entry editors retain their identity.
- **Discriminated Branches:** Select a declared branch to edit its typed children. Reselecting the current branch preserves its data. Switching to another branch replaces the old payload with the new discriminator; only eligible shared initialization fills missing children. Old branch editors are disposed, not retained as a hidden answer cache.
- **Independent Child Validation:** Editing or correcting one child field does not invalidate healthy sibling fields. Unfinished drafts remain preserved while navigating between containers.

### Journeys and Disclosure

Setup definitions can organize configuration into guided experiences:

- **Experience Selector:** Switch between authored journeys (e.g., *Recommended*, *Production*) or neutral *Configure*.
- **Optional Editors:** Toggle **Show optional editors** to expand optional detail. Turning it off returns to authored disclosure without changing answers, initialization or current preparation.
- **Error Visibility:** Missing required answers and active validation errors remain visible and accessible regardless of the active journey.

### Definition Language and Direction

The definition locale selector uses admitted public translations with base-text
fallback for field titles/descriptions, choice labels and branch titles.
Instructions, units, choice explanations and static guidance links also feed
accessible help. Literal map keys are local answer data, not translated labels.
Changing locale does not change typed values, answer revision or prepared output.
It also preserves the selected experience. File paths and filenames keep their
left-to-right order within right-to-left layouts.
The same workspace selection refreshes provider action labels, window controls,
field guidance and import review text in English or Arabic. Other provider
languages fall back to English without changing the computer's language settings.

Validation errors retain visible text as well as a distinct color and weight.
The surrounding layout follows the selected locale where supported; Desktop
does not provide a manual direction switch or claim full right-to-left support.
Experience and optional-detail controls belong to Configure.
Definition metadata uses its admitted translations. Shipped controls use the
workspace's English/Arabic resources, falling back to English for other
definition languages. Before a workspace is loaded, the process UI culture
selects the initial shipped text. This is not complete translation coverage.

### Validation and Preparation

In **Review outputs**:

1. Review whole-configuration readiness. **Validate** reveals current correction
   guidance and opens the affected section/page before requesting focus.
2. Select the eligible declared outputs in **Outputs to prepare**. The first
   eligible output starts selected. With none selected, preparation is disabled.
3. Choose an existing destination directory. One selected output can use a
   filename override; multiple outputs use their declared filenames.
4. **Prepare selected outputs** validates and prepares the current selection.
   Preparation does not write files, overwrite anything or apply configuration.
5. Inspect readiness and consequences, then deliberately **Save prepared outputs**.
   Saving consumes that preparation. Selection, destination, filename or answer
   changes require a fresh preparation.

Cancellation or an edit can retire preparation without making the answers
invalid. Wait for the active operation to settle, review the current answers and
prepare again. A preparation failure is reported separately from validation
errors; it does not identify a field that needs correction.

### Importing Existing Files

Review existing `.json`, `.yaml`, or `.env` files against the selected definition:

1. Expand **Compare or fill from an existing file** and select its **Source output format** independently of the export checkboxes. A filename does not establish its scope or provenance.
2. Leave the purpose at **Compare with this definition**. Choose a file or enter its path, then start the review. Input is bounded to 4 MiB and stays local.
3. Review compatibility, coverage, finding completeness and autofill eligibility separately. Imported-file issues do not mark current workspace answers invalid. **Explain schema** opens declared guidance, never a current list row or map entry identified by an imported ordinal.
4. To adopt recovered values, deliberately choose **Fill fields**. Adoption rechecks current answers, omissions and drafts. A report never grants overwrite permission. Changing the purpose, artifact or source, cancelling, editing answers or replacing the definition retires the comparison.

Comparison and adoption return control to the native interface between bounded
work batches. **Escape** requests cancellation; the busy state remains until
the operation and owned input finish cleanup. A cancelled or superseded result
cannot restore a report or move focus later.

Comparison leaves current editors, accepted answers, origins, omissions, input
revision and prepared output untouched. Missing required imported members are
reported only where the selected mapping proves absence; settings outside its
coverage remain unassessed. Structural output changes may require regeneration.
The report cannot establish historical renames, release provenance, deployment
state or target acceptance.

**Fill fields** applies admissible recovered values atomically, replacing only
untouched initialization. Explicit conflicting answers, omissions, pending
invalid drafts, unmapped members or invalid supplied values refuse the whole
adoption. No best-effort subset is applied. Resolve conflicts deliberately, or
repair a separate copy of the file and compare again. Human-readable outputs and
ambiguous/lossy mappings may not support comparison or autofill.

### Custom Desktop storage integrations

Implementers of `IStorageDialogService` must now supply
`ReadImportAsync(CancellationToken)` returning `Task<StorageSelection<BoundedFileInput>>`.
Open the selected provider's stream rather than translating its URI into a
native path. Bound acquisition to 4 MiB and finish provider stream/item cleanup
before returning the caller-owned input; clear acquired input on failure or
cancellation. The Desktop caller clears/disposes returned input after review.
This mandatory method intentionally breaks older implementations; there is no
default fallback. Definition and output selection still require local paths and
return `StorageSelection<Uri>`. Report dismissed, unavailable and nonlocal
selections through `StorageSelectionStatus`; only `Selected` transfers a value.
Token cancellation throws `OperationCanceledException`. Do not encode outcomes
in exception messages.

---

## Protected Saving

### Linux Protected Save Contract

> [!IMPORTANT]
> **Linux Protected Save Contract (`0600`):**
> On Linux x64, Configurator writes configuration files using a native create-only writer with owner-only (`0600`) permissions. Existing files are never overwritten. Protected saving fails closed on unsupported platforms without plain-file fallback.

To publish files safely:
1. Choose an existing directory and prepare the selected outputs. For one file,
   an optional filename override accepts up to 128 letters, numbers, dots,
   dashes or underscores; multiple outputs retain their declared filenames.
2. Deliberately click **Save prepared outputs**.
3. The writer verifies that no target files exist before committing any file to disk.

### Understanding Publication Outcomes

The desktop client separates installation from verification:
- `installation-established`: The file was successfully written with restricted permissions.
- `save-installed-unverified`: The file was created, but immediate post-installation verification failed. Inspect the file manually before using it.
- `cleanup-failed`: Temporary writer resources could not be cleanly released. Review installation and verification facts separately.

If a later file in a bundle fails, Configurator does not roll back earlier
installations. Immediate verification records what was checked during that
attempt; it does not guarantee the file's current integrity. Review
**Publication facts** and inspect installed or unverified destinations manually.
Select only failed or unattempted outputs, resolve the conflict, then prepare
again using fresh destinations.

---

## Local Profiles And Key Custody

> [!NOTE]
Set an absolute private profile directory in **Settings → Privacy &amp; Host**.
Use **Open → Saved profile** to list and open immutable revisions. Listing does
not verify a revision; opening authenticates it against the currently admitted
definition. Choose one named method for each attempt: **Device key (OS keyring)**
or a **Portable passphrase** choice. A failed lookup never creates a key or tries
another recipient.
Leaving the profile view or collapsing it clears any unsubmitted passphrase
and confirmation. This does not change the stored revision or active answers.
Submitting a save clears both inputs before the operation starts. If the
profile control encounters an unexpected error, `profile-operation-failed`
identifies that error without displaying the submitted credentials.

For a fresh workspace, choose one of the four modes. Confirm a new portable
passphrase exactly; it needs at least 15 Unicode characters. Creating a device
recipient is a separate explicit action. Saving with only that recipient requires
the displayed loss acknowledgement. An opened encrypted profile preserves its
mode when saved with fresh encryption and a new snapshot identity.

Blind retained fields show only declared paths and whether the field is still
retained. Confirm retirement
of a selected field before entering its replacement in Configure; undo cannot
recover the retired value. The profile view shows advisory field and schema
findings without displaying answers.
To produce an upgraded target file from a blind profile, select one output and
its destination in **Review**, choose **Prepare selected outputs**, and then
**Save prepared outputs**. Preparation checks the retained values without
displaying them or writing a file. Save uses the restricted native writer and
reports the attempt in Review without making the output available for preview
or copy.

After saving, list and select that exact revision and check its portable recipient
alone. Verification uses no device key and covers only the saved ciphertext
reference held in this session. A historical opened file without that reference
remains unverified. Comparison baselines report public equality only when the
definition digest matches; secret equality without a held comparison key is
unavailable. A baseline cannot restore answers. Creating a baseline from an
already opened profile is refused rather than serializing an incomplete snapshot.

The affected builds, profile workflow regressions and scoped English/Arabic
native profile checks passed with synthetic data. Visual checks covered three
sizes and three themes, including corrected left-to-right directory paths within
Arabic layouts. Actual OS keyring and assistive-technology qualification remain
separate; these checks do not certify the entire Desktop application.

Profiles distinguish compare-only, import-upgrade-only, inspectable-encrypted
and existing deliberate unencrypted target output. The native store uses opaque
profile/snapshot filenames under an adapter-selected private root. Application
or environment labels never select filesystem authority.

Convenience keys belong to the current user's OS keyring. A missing lookup never
generates a replacement. Locked, denied and unavailable services remain distinct
from a missing key. Linux creation may require an OS prompt; cancellation does
not guarantee that native work has stopped or that no entry was created.
Windows credentials persist for the same user on that computer; fresh IDs avoid
intentional replacement of an existing credential. These adapters' tests do not
qualify actual keyrings on every host, and Windows key storage does not enable
protected Windows file saving.
macOS uses the user's default file keychain. Its classic interaction policy is
temporarily disabled and restored around each operation; this does not qualify
actual prompt behavior or unsigned packages. Keychain storage also does not
enable protected macOS file saving.

Keep an independent portable recovery credential and test the exact copied
snapshot before relying on it. Device/account reset or loss of all usable keys
can make snapshots unrecoverable. Reinstallation cannot reconstruct them.
Uninstall may preserve or remove files/OS entries depending on packaging; neither
survival nor destruction is guaranteed. Disposal does not delete keyring entries,
and changing new snapshots does not revoke old copies or rotate target secrets.

`configurator://` registration and remote PaaS/secret-manager synchronization
remain separate future work under the
[proposed design decision](../internal/adr/ADR-encrypted-local-profiles-and-target-apply.md).
No target authentication, remote apply or network authority follows from local
profile preparation.

When Infisical and Azure Key Vault support arrives, it will use ISLAMU SecretKit
inside Desktop, not vendor CLIs, and secret values will never pass through a CLI.
Planned sign-in options:
- **Azure:** your organization's own Entra client ID, or an existing `az login`
  that you explicitly choose to reuse. The latter helps when your tenant has not
  yet approved a new application.
- **Infisical:** a Universal Auth machine identity first.

See the [secret-store decision](../internal/adr/ADR-secret-store-integration-and-credential-sources.md).

---

## Window Closure & Pending Tasks

Closing the window while background reads or writes are active triggers cooperative cancellation:
- **Automatic Settlement:** The window waits up to two seconds for active preparation, reads or writes to settle. It closes normally if that work finishes while the close request is active.
- If the close request encounters an internal error before it can settle, the window stays open and shows a retry message. Any active operation still owns its cleanup.
- **Stay Open:** If work remains after the deadline, choose **Stay open** to keep the window accessible while it settles. This does not undo cancellation or release the active operation.
- **Force Close:** After the deadline, choose **Force close** to close without waiting for the unknown outcome. Forced closure cannot guarantee that no file was written, roll back installation or erase managed memory. Inspect destination files manually.

## Answer Custody and Qualification Limits

Answers and drafts remain transient local workspace state, not a persistent
answer store or public metadata. Replacing or closing the workspace disposes
its editors; answer edits invalidate preparation. Managed input strings cannot
promise secure memory erasure. Prepared artifacts remain private and saving
still crosses the native protected-save boundary above; typed controls and
localized metadata grant no target acceptance or apply authority.

Phase 10 typed v2 control documentation does not qualify a physical native host
or installed package. Headless window/control tests cannot establish those
properties, native assistive-technology behavior or translation quality.
Definition-standard-redesign Phase 12 qualification remains separate.
