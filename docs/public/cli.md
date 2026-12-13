# Command-Line Interface (CLI)

`islamu-configurator` is an offline command-line preparation tool. It reads
bounded declarative definitions and private answer workspaces to validate and
prepare declared configuration artifacts (`.env`, JSON, YAML).

The CLI is designed for headless servers, automation pipelines, and CI/CD workflows. It never contacts target servers or administers running systems.

### Prepare a local `.env.schema` without a release

Select both `--source-format env-spec` and `--environment-dialect docker-run`
or `compose`. Nothing is inferred from a filename. Start with:

```bash
islamu-configurator --machine definition check --source ./example.env.schema \
  --source-format env-spec --environment-dialect docker-run
```

Read `localOrigin` before continuing: it lists the destination dialect, original
transformation classes and counts, manual inputs left unset, and available artifact
IDs. A source literal or secret-manager reference is not an answer. Supply a separate
private answer snapshot to `artifact validate`, `coverage`, `create`, `bundle-check`
or `bundle-create` with `--definition` pointing to the schema and the same two
format options. `definition answer-schema` can write an identity-free editor schema.
Each invocation opens the selected source afresh. Checking it or generating the
editor schema reads no private answers. When you prepare a draft, coverage still
counts missing required inputs, even when preparation can defer a secret.
Only `bundle-create --draft` requests draft preparation. A deferred secret isn't
a completed input, and unresolved protected dependencies may prevent even a draft.
Native export creates new owner-only files; it never replaces existing files.
Local mode does not produce a release, a share link, history or a reusable profile.

Use `--machine` before or after the command to receive one JSON result envelope:
`islamu-configurator --machine doctor` and `islamu-configurator doctor --machine`
are equivalent. Invalid arguments produce a usage result without echoing input
values or private paths.

> [!NOTE]
> **Getting Started:** If you are running Configurator for the first time with synthetic example files, see the [Prepare a configuration offline](getting-started.md) guide.

For portable bounded-v0.0.1 adoption, start with the
[integration workflow](integrating.md), then the
[definition reference](definition-reference.md) and
[cookbook](definition-cookbook.md). Product and public contract versions remain
`0.0.1` throughout development. Authoring/runtime, private answers and machine
receipts each have one current format, with no compatibility adapter or alias.

For exact command, operation and option vocabulary and declared bounds, use the
[generated command reference](cli-command-reference.md). It projects the current
machine schema, not option meaning or host qualification. The procedures below
and the [technical contract](../internal/CLI_CONTRACT.md) own those explanations.

The source test suite exercises every executable route with independently
specified inputs, output intent and receipt expectations. It also checks missing
required options, unknown options, duplicate mode flags, conflicting output
modes and malformed input documents. Process tests exercise usage failures,
signals and broken delivery through the executable. These checks establish local
command behavior; package and other-host qualification remain separate under
[packaging](packaging.md).

## Qualified pre-release scope

The repository records standalone Linux x64 CLI qualification for complete
preparation, incomplete answers and create-only existing-file conflicts. This
source-based documentation correction did not rerun those exercises. Consult
[current status](../internal/STATUS.md) and the
[operations record](../internal/OPERATIONS.md#definition-v2-qualification) for
the exact evidence and its contract versions. Qualification does not
establish target acceptance, another host's protected-save support, installed
adoption, assistive-technology compatibility or stakeholder/scholarly proof.
The target still owns semantic validation and permission to apply the files.
See [packaging](packaging.md) for host boundaries and the
[technical conformance profile](../internal/DEFINITION_CONFORMANCE_PROFILE.md)
for the bounded definition mechanisms and limits.

## Save and recover local profiles

The command family is `profile save|list|inspect|unlock|diff|upgrade-plan|adopt|slots|recovery-check`.
Use `--machine` to capture complete opaque identifiers and publication receipts.
No command grants target apply permission.

Choose one save mode: `compare-only` strips protected values and cannot restore
them; `import-upgrade-only` retains encrypted values for restricted composition;
`inspectable-encrypted` retains an encrypted inspectable profile, while CLI
unlock still reports status only; `unencrypted-target` exports an ordinary target
artifact through the native restricted writer.

```bash
islamu-configurator profile save --store ./profiles \
  --definition configurator.yaml --input answers.json \
  --mode import-upgrade-only --environment-context production \
  --passphrase-file ./portable-passphrase \
  --confirm-passphrase-file ./portable-passphrase-confirmation --machine
islamu-configurator profile list --store ./profiles --offset 0 --limit 16 --machine
```

Passphrases use exactly one `--passphrase-stdin` or `--passphrase-file`.
There is no argv or environment passphrase option. Input is strict UTF-8,
at most 1024 bytes; new passphrases require at least 15 Unicode scalars.
No newline is removed, so provide the exact same bytes when reopening.
Never put credentials in arguments or filenames. Answer stdin cannot also be
passphrase stdin. Private paths are not echoed in results.

Encrypted save requires an explicit nonempty `--environment-context` of at most
256 characters. It is authenticated payload input; the CLI does not infer an
environment or supply a default. Comparison saves may use the same option to
retain a consistent comparison context.

Creating a portable recipient requires exactly one
`--confirm-passphrase-file` or `--confirm-passphrase-stdin`, with the same
1024-byte strict UTF-8 bound. Confirmation must match the primary bytes exactly:
no whitespace trimming or Unicode normalization occurs. Length is not entropy.
Only one of answers, primary passphrase and confirmation may consume stdin.
Existing unlock credentials require no creation confirmation.

The fixed reviewed policy is JSON JWE, `A256GCM`, `PBES2-HS512+A256KW`,
and PBKDF2-HMAC-SHA512 at 600000 iterations. Optional `--cipher` and `--kdf`
assert those exact cipher and key-algorithm identifiers; unsupported identifiers
are rejected. There is no alternative cipher selection or cost override.

For native device credentials, encrypted save accepts `--device`, optionally
alongside an independent portable passphrase. Device-only save additionally
requires `--acknowledge-device-only`: losing access to that device, account or
keyring can make recovery impossible. Lookup during reopening never creates a
replacement key. Native keyring and protected-save support require separate host
qualification; an unavailable host refuses without an ordinary-file fallback.

Select a stored revision with `--store`, `--profile-id` and `--snapshot-id`.
Alternatively, portable inspect/unlock/planning/adoption can read an explicitly
selected local `--input` file. Recipient indices are zero-based; a configured
device recipient occupies index zero, before portable recipients. `inspect` and
`slots --action inspect` report unverified container structure, not authenticated
identity or working recovery. `unlock` authenticates but never exports answers.

```bash
islamu-configurator profile unlock --input ./saved.cfgvault \
  --recipient 0 --passphrase-stdin --machine
islamu-configurator profile adopt --input ./saved.cfgvault \
  --definition ./target.yaml --source-definition ./original.yaml \
  --artifact config --output ./prepared.json \
  --passphrase-file ./portable-passphrase --machine
```

Adoption requires a deliberate restricted destination; `--output -` is rejected.
Optional `--answers` supplies public or explicit replacement answers. The
authenticated encrypted payload already embeds the admitted historical
definition; an external copy is optional and must match if supplied.
Retained blind values pass through
scoped composition directly to protected output, without an answer dump or
preview. Target validation can still require replacement values.

`diff` and `upgrade-plan` take `--definition` and optional `--source-definition`.
Use `--comparison` for a stripped baseline instead of an encrypted input.
Optional `--baseline` compares against another local comparison baseline.
With `--baseline`, `--source-definition` describes that before-baseline schema,
independently of the current encrypted profile's embedded history. Missing
before-schema evidence leaves supported comparisons explicitly unavailable.
Results report eligibility, schema changes and unavailable comparisons; no
independently held comparison key means no claim of protected equality.
Plans always require revalidation during actual adoption.

Capture the saved snapshot's ciphertext digest and opaque identities as a
trusted reference. Do not compute a new digest from an untrusted replacement
and treat that as the saved reference.

```bash
islamu-configurator profile recovery-check --store ./profiles \
  --profile-id PROFILE_UUID --snapshot-id SNAPSHOT_UUID \
  --recipient 0 --expected-digest TRUSTED_SHA256 \
  --passphrase-file ./portable-passphrase --machine
```

Supply the saved reference's device routing UUID with `--device-recipient-id`
when present, and select a portable recipient after it. Recovery checking uses
no device keyring; success verifies only the selected recipient and exact file,
not every backup or whether a human has retained the passphrase safely.

`slots --action reseal` uses the stored revision's ordinary unlock options and
exactly one `--new-passphrase-stdin` or `--new-passphrase-file`, plus
`--confirm-passphrase-stdin` or `--confirm-passphrase-file` for that new value.
Only one of old passphrase, new passphrase and confirmation may consume stdin.
Resealing creates a fresh immutable
snapshot with the new portable recipient; it does not revoke access to old
copies, rotate target credentials or delete historical keys.

If every working recipient is lost, reinstalling Configurator or contacting
support cannot reconstruct it. Uninstall/reset may remove or preserve files and
OS entries; neither outcome is guaranteed. Keep independent recovery material
separately and test the exact copied snapshot. See
[import and recovery guidance](import-and-compare.md).

## Generate or derive a secret locally

`secret generate` uses the selected field's admitted `x-configurator.secret`
recipe. `--pointer` is a literal JSON Pointer into answer values, including
escaped property names and numeric array positions; it is never a field ID.
The contextual input may be incomplete. Only the selected answer changes, and
the receipt still reports incomplete readiness for unrelated missing answers.
An explicit generation request can supply an omitted leaf. An omitted parent
object or array must first be supplied in the input workspace.

```bash
islamu-configurator secret generate \
  --definition configurator.yaml --pointer /password \
  --input answers.json --output new-answers.json --machine
```

For entered-input hash or digest recipes, use `secret derive` with exactly one
`--secret-input-file` or `--secret-input-stdin`. Input is bounded strict UTF-8;
no newline is removed. Never put private input in command arguments. Algorithms,
encodings and work factors come from the definition and cannot be overridden.

```bash
islamu-configurator secret derive \
  --definition configurator.yaml --pointer /passwordHash \
  --input answers.json --output new-answers.json \
  --secret-input-file private-input.txt --machine
```

When a hash or digest recipe generates its original password, `secret generate`
also requires `--generated-password-output original-password.txt`. Both output
destinations must be fresh, distinct and different from the inputs. The original
password is written first as restricted UTF-8 without an appended newline; the
updated answer workspace is written second. A second-write failure preserves
the original-password file and reports its `generated-password-output` receipt
as installed. Keep that file and inspect the receipt before choosing recovery;
there is no automatic deletion, overwrite or retry and no two-file transaction.

Secret command receipts omit artifact digests, values and private paths. They
identify output artifacts by logical IDs only. Source input remains unchanged.
Issuer-managed, existing-only, read-only, inactive and nongeneratable fields
refuse local operations. Successful generation establishes local policy
conformance, not acceptance or permission to apply configuration at the target.

---

## Invocation Basics & Confidentiality

The CLI operates in two mutually exclusive output modes:

- `--text`: Human-readable terminal output formatted using Spectre.Console.
- `--machine`: Healthy delivery emits one UTF-8 JSON envelope and one trailing
  newline, together at most 65,536 bytes. A broken stream may leave partial
  output; no replacement envelope or automatic replay follows.

Human result panels use English or Arabic according to the invocation's captured
UI culture, with English fallback for other languages. Machine output keeps the
same identifiers and format in every locale. Command help uses Spectre's standard
formatting.

All command blocks below use **Bash**, with a current packaged
`islamu-configurator` on `PATH`, from the checkout root. For source invocation,
complete [build prerequisites](../../PROJECTS.md), then replace that executable
with `dotnet run --project src/Configurator.Cli --configuration Release --`;
this may restore/build and is not an offline installation procedure.
Read-only operations can be rerun. Write examples require an existing trusted
parent directory and an absent destination filename; they never overwrite.
Choose fresh destinations on a rerun and inspect partial results first.
If cancellation interrupts a protected file write, check each artifact's
`writeStatus`. A `written` result means the file was installed. An `unknown`
result means the CLI could not confirm installation. Check that destination
before retrying, even if the operation exited with an I/O failure. Later bundle entries
marked `not-attempted` were never reached.

```bash
# Display human help
islamu-configurator --help

# Generate a configuration file with machine receipt
islamu-configurator artifact create \
  --definition examples/minimal-self-hosted/setup-definition.json \
  --artifact configuration \
  --input examples/minimal-self-hosted/answers/complete.json \
  --output ./prepared-service.json \
  --machine
```

This runnable example uses the maintained synthetic fixture and writes one
restricted file on a supported Linux host; it does not configure a live service.
For the remaining runnable examples, define these Bash variables once:

```bash
definition=examples/minimal-self-hosted/setup-definition.json
answers=examples/minimal-self-hosted/answers/complete.json
existing=examples/minimal-self-hosted/expected/service.json
```

### Private answer format and presence

The following is the maintained `answers/complete.json` fixture, formatted for
reading, not an unwrapped answer object:

```json
{
  "answerContractVersion": "0.0.1",
  "values": {
    "metrics.enabled": true,
    "service.credential": "synthetic-placeholder",
    "service.mode": "extended",
    "service.name": "sample"
  },
  "omitted": []
}
```

Values use exact schema property names, not generated presentation field IDs.
`service.name` is a literal root name, selected by `/service.name`, not
`/service/name`. Names are case-sensitive and are not Unicode-normalized.
Omissions are concrete RFC 6901 pointers (`~0` escapes tilde; `~1` escapes slash).
Supplied and omitted locations cannot conflict, and omissions cannot overlap.

### Deployment recipes, component scopes and destinations

When a definition declares deployment choices, put its ordinary recipe and
scope answers in this same answer workspace. The definition owns their exact
property names, compatible choices and initial values. There are no separate
recipe or scope command options. An explicit answer takes precedence over an
initial value; an explicit omission does not silently restore that value.

Readiness covers the selected component scope. A complete dashboard-only
workspace can prepare its declared dashboard destination without worker
credentials. Selecting a dashboard artifact from an all-component workspace
still requires every obligation in that scope. An artifact outside the selected
scope rejects, including requests through `bundle-check` and `bundle-create`.
Inactive answers may remain in the private input workspace but are excluded
from prepared output.

For `artifact compare`, `check-existing` and `prefill`, supply `--answers` with
the current workspace when the definition uses deployment context. Inspection
uses those explicit public controls and the selected artifact's declared
environment dialect; it does not infer deployment choices from a filename or
imported keys. Compare does not write or mutate that workspace. Use the declared
artifact ID to choose between process environment files and Compose inputs;
their quoting rules differ. Component readiness never establishes complete
deployment readiness or target acceptance.
In machine receipts, `preparation: "ready"` records successful local preparation
for the selected scope. `readiness` can still be `incomplete` because
`host-validation-required` remains outstanding; `targetAcceptance` stays
`unassessed`.

Required means presence, not nonblank: false, zero, empty strings and empty
containers remain supplied values, subject to their constraints. Null counts as
present only where nullable. Standard `default` is descriptive and never
inserted. `x-configurator.initialValue` initializes eligible missing values;
explicit omission suppresses it. Reset removes the override and omission,
restoring initialization eligibility. Suggested values require deliberate
adoption. Children cannot initialize an absent optional container into existence.
The fixture's literal keys and private 0.0.1 envelope are independent of runtime 0.0.1
and command 0.0.1.

### Confidentiality & Secret Handling

All answer-derived configuration output is **restricted**, even if individual fields are marked public. The CLI guarantees:
- **No Answers on stdout:** Generated configuration files are never written to standard output. Only public metadata (such as `catalogue list`) may use `--output -` in text mode.
- **No Answers in Arguments:** Answers cannot be passed as command-line arguments or ambient environment variables. They must be supplied via a local file or redirected standard input (`--input -`).
- **Value-Free Diagnostics:** Error messages contain structural RFC 6901 JSON pointers and diagnostic codes, never private user input or credential plaintext.

> [!IMPORTANT]
> **Linux Protected Save Contract (`0600`):**
> On Linux x64, the CLI uses a native create-only writer to publish files with owner-only (`0600`) permissions. Existing files are never overwritten. On unsupported hosts or unsafe targets, file writes fail closed.

---

## Command Reference

The CLI uses strict, case-sensitive option parsing:

| Command | Required Options | Optional Options | Description |
| --- | --- | --- | --- |
| `info` | *(none)* | *(none)* | Report build version, contract versions, schema catalog, and host capabilities |
| `schema list` | *(none)* | *(none)* | List embedded public schemas with kinds, IDs, and canonical SHA-256 digests |
| `schema export` | *(none)* | `--kind` | Export an embedded public JSON Schema (`authoring`, `runtime`, `answers`, `command`, `fixtures`, `store-curation`) |
| `catalogue list` | `--definition`, `--output` | `--dry-run` | List all declared field keys and structural metadata |
| `catalogue describe` | `--definition`, `--key`, `--output` | `--dry-run` | Inspect detailed activation and constraint metadata |
| `artifact create` | `--definition`, `--artifact`, `--input`, `--output` | `--input-revision`, `--format`, `--dry-run`, `--answers` | Generate a declared configuration artifact (including `.env` via `--format dotenv`) |
| `artifact validate` | `--definition`, `--artifact`, `--input` | `--input-revision`, `--format`, `--answers` | Verify answer constraints against schema rules (and optional artifact format) |
| `artifact diff` | `--definition`, `--artifact`, `--input`, `--baseline` | `--input-revision`, `--answers` | Compare candidate answers against a baseline |
| `artifact coverage` | `--definition`, `--artifact`, `--input` | `--input-revision`, `--format`, `--answers` | Report provided vs missing required fields |
| `artifact import` | `--definition`, `--artifact`, `--input`, `--output`, `--expected-revision`, `--revision-field` | `--input-revision`, `--format`, `--dry-run`, `--answers` | Prepare an import artifact with explicit revision binding |
| `artifact check-existing` | `--definition`, `--artifact`, `--input` | `--answers`, `--input-revision`, `--format` | Verify if a local file can be reverse-mapped to answers |
| `artifact compare` | `--definition`, `--artifact`, `--input` | `--answers`, `--detail`, `--offset`, `--limit`, `--expected-detail-digest` | Assess an existing file against the selected definition without changing answers or files |
| `artifact prefill` | `--definition`, `--artifact`, `--input`, `--output` | `--answers`, `--input-revision`, `--format`, `--dry-run` | Ingest local configuration into a JSON answer workspace |
| `artifact bundle-check` | `--definition`, repeated `--artifact`, `--input` | `--input-revision` | Validate multi-artifact bundle readiness |
| `artifact bundle-create` | `--definition`, repeated `--artifact`, `--input`, `--output` | `--input-revision`, `--dry-run`, `--draft` | Create all bundle artifacts in the target directory (with optional `--draft` for secret-deferred incomplete bundles) |
| `doctor` | *(none)* | `--require` | Check host capabilities and schema status; fail closed when a required capability (e.g. `protected-write`) is unavailable |
| `definition init` | `--project-id`, `--name`, `--application-version` (unless forking); `--environment-dialect` for `--from-env-schema` | `--root`, `--output`, `--format`, `--fork-from`, `--from-env-example`, `--from-schema`, `--from-env-schema`, `--on-unsupported`, `--accept-bounded-semantics` | Initialize a source, or fork to a new family with explicit output |
| `definition check` | *(none)* | `--source`, `--root`, `--against` | Verify maintainer source syntax and canonical hash |
| `definition lint` | *(none)* | `--source`, `--root`, `--against`, `--quality`, `--strict`, `--detail`, `--offset`, `--limit`, `--expected-detail-digest` | Admit source and report bounded authoring warnings without publication |
| `definition inspect` | *(none)* | `--source`, `--root`, `--offset`, `--limit`, `--expected-detail-digest` | Inspect public output options, next actions and suggested-value links without reading answers or writing files |
| `definition describe` | *(none)* | `--source`, `--root`, `--offset`, `--limit`, `--expected-detail-digest` | Page public declared fields, artifacts, types, requiredness, sensitivity, and secret policy without reading answers |
| `definition diff` | `--against` | `--source`, `--root` | Compare a baseline and candidate definition by exact field and artifact IDs, separating behavioral impacts from display-only edits |
| `definition test` | `--fixtures` | `--source`, `--root` | Execute a bounded data-only synthetic conformance fixture suite against the definition without external commands |
| `definition build` | *(none)* | `--source`, `--root`, `--against`, `--output`, `--id-map` | Compile maintainer source into distribution JSON |
| `definition revise` | `--output` *(when changed)* | `--source`, `--root`, `--against` | Increment revision if source contents changed |

`--version` prints the compiled build version directly (`--version --machine` emits a single `info` envelope with build, contract, and capability metadata) without invoking external tools or reading files. `--machine` and `--text` are common mode options. Output is optional on
`--dry-run` operations; no destination preflight or publication occurs.
`--format` must match the selected artifact, not request conversion.
`--input-revision` is a nonnegative local snapshot revision, not the definition
revision or target revision hash.

Removed legacy routes (`env`, `catalogue show`, `artifact open|format|export|preview`, and `definition schema`) fail with exit code `64` (`Usage`) without alias fallback; use `artifact create|validate`, `catalogue describe`, and `schema list|export`.

Detail options (`--detail`, `--offset`, `--limit`,
`--expected-detail-digest`) are for read-only `definition check|lint` and
`artifact validate|check-existing|bundle-check|compare`; they require machine
mode. `findings` needs an assessment. Bundle selection takes up to 64 distinct,
repeated `--artifact` flags, not CSV `--artifacts`.

Normally `--input` supplies private answers. For `check-existing`, `compare`
and `prefill`, it supplies an existing projected file. On `check-existing` and
`prefill`, `--answers` optionally supplies the current workspace for conflict
checks and explicit deployment context. On `compare`, it supplies the context
for inspection without adopting or comparing private workspace values. On
other operations admitting `--answers`, it supplies answers while
`--input` becomes an artifact to verify against recomposition; `format` writes
canonical composed bytes, not arbitrary reformatted input. At most one private
input can use redirected stdin; definitions must be local files. Interactive
stdin is rejected without prompting.

---

## Command Examples

### Authoring diagnostics and schema discovery

`definition inspect --source configurator.yaml --machine` returns a `workflow`
page. It reports option IDs, action targets and priorities, static schema pointers,
condition presence and structural counts. It excludes authored titles, descriptions,
predicate operands, initial values and answers. Human mode displays the same bounded
inventory. Inspection uses public authoring source discovery, without reading revision
anchors or accepting answer and output paths.

Pages default to 16 entries and accept `--limit` from 1 through 32. Options,
next actions and suggested-value links share one inventory ordered by their schema
pointer IDs. `total` and `retainedCount` describe the complete inventory;
`returnedCount` describes this page. Continue with the returned `nextOffset` and
`--expected-detail-digest` set to the workflow's `digest`. The last page has a null
`nextOffset`; an empty graph returns an empty terminal page. The digest binds the
admitted public definition, so any source change requires restarting at offset zero.
It does not authenticate the publisher.

The CLI shortens pages to fit the 8,192-byte workflow budget and the invocation's
output limit. Always advance by `nextOffset`, rather than adding the requested
limit. Missing or mismatched continuation digests, offsets beyond the inventory,
and individual entries that cannot fit produce explicit errors. No links are
silently discarded. Inspection does not evaluate conditions against private values
or promise that a proposed action is currently eligible.

For reusable values, author `suggestedFrom` only where the provider establishes
matching semantics, types and sensitivity. Equal names alone do not establish that
two settings mean the same thing. `definition lint --quality` adds Core's
structural authoring advisories. Warnings leave the exit code unchanged by
default. Use `--strict` to fail on warnings with exit code 65. Combine both
flags to include quality advisories in that decision.

```bash
islamu-configurator --version
islamu-configurator info --machine
islamu-configurator schema list --machine
islamu-configurator schema export --kind authoring --machine
islamu-configurator schema export --kind fixtures --text
islamu-configurator definition describe \
  --source examples/minimal-self-hosted/configurator.yaml --machine --limit 16
islamu-configurator definition lint \
  --source examples/minimal-self-hosted/configurator.yaml --machine \
  --detail diagnostics --limit 16
```

Schema kinds are exactly `authoring` (default), `runtime`, `answers`, `command`,
`fixtures`, and `store-curation`. `schema list` summarizes every embedded public
schema with its kind, ID, and canonical SHA-256 digest. `schema export --machine`
returns a `schema` object containing its kind, ID, canonical digest,
`bounded-v0.0.1` profile, capabilities, document, and independent
authoring/runtime/answer versions (`0.0.1`). Text mode prints only the public
schema document bytes. Discovery takes no source, input, output or root authority.

`definition describe --source configurator.yaml --machine` returns a paged
`definitionDescription` inventory (default and maximum `--limit 16`) containing each
declared field's ID, schema pointer, type, sensitivity, requiredness, optional
secret policy (`acquisition` when declared), output reach, and the definition's
declared artifacts. `outputReach` is `never` (setup only), `conditional`
(only guarded routes), or `always` (at least one unguarded route when supplied
and applicable). Describe reads no answers and cannot confirm output eligibility
or preparation. Non-initial pages require `--expected-detail-digest` bound to the
returned digest so any source change restarts at offset zero.

Add `--tag network` to `definition describe` to see only fields marked with
that tag. A filtered page is labeled and its pagination digest is specific to
that tag. Use `definition answer-schema --definition definition.json --tag
network --output network.schema.json` for a value-free schema view. It can
include untagged dependencies or refuse a slice it cannot represent.
Neither view may replace full answer validation or artifact preparation.

**العربية:** يعرض الخيار `--tag network` الحقول الموسومة في أمر
`definition describe`. ويصدره أمر `definition answer-schema` على هيئة عرض
بلا قيم، وقد يتضمن الحقول اللازمة التي لا تحمل الوسم. العرض ليس بديلاً عن
التحقق من الإجابات أو إعداد المخرجات باستخدام التعريف الكامل.

Lint runs the same admission as check, then reports descriptive defaults,
advisory formats and missing output update/restart advice as warnings. Warnings
alone succeed; unsupported source still fails admission. Lint never revises or
publishes source. A bounded report overflow fails explicitly rather than hiding
unreported diagnostics.

Parser and compiler diagnostics preserve their fixed code and optional value-free
coordinates (`line`, 1-based Unicode-scalar `column`, 0-based original UTF-8
`byteOffset`, plus optional public `source` span with schema pointer, zero-based
document index, and start/end line/column). Raw exception messages, unknown keys,
input snippets, and private paths are never echoed. Answer diagnostics can
instead carry a revision-bound `correction` with a field
ID and typed `property`, `arrayRow`, or `mapEntry` segments. Map entries use
ordinals, never private keys. A numeric declared property remains a property.
Do not apply a correction after changing the input revision.

Cross-field diagnostics carry a `constraintId` and may include `targets`
containing revision-bound correction coordinates for the affected fields.
Warnings remain visible without failing preparation. The CLI does not echo
rule messages or any answer values.

Locations may stop at the nearest representable ancestor: pointers are limited
to 256 characters; corrections to 32 segments and 256 aggregate declared-name
characters. For omitted diagnostics, request `--detail diagnostics`, use the
returned `nextOffset`, and send `--expected-detail-digest` on noninitial
pages. A digest mismatch means the public diagnostic view changed: restart at
offset zero. Values and native paths are never recovery identifiers.

### Catalogue Inspection

Use `catalogue list` to inspect definition structure without supplying answers.
Copy the field's `id` exactly into `catalogue describe --key` or
`artifact import --revision-field`. An ID starting with `f-` must include all
64 lowercase hexadecimal digits that follow the prefix. A malformed ID returns
exit code `64` (`Usage`) before file access. If the ID is valid but absent,
check that the catalogue came from the same definition. Keep the original
property name in the answer file, even when the catalogue shows a generated ID.

```bash
# List all declared fields to a JSON catalogue
islamu-configurator catalogue list \
  --definition "$definition" \
  --output catalogue.json \
  --machine

# Describe constraints and activations for a specific field
islamu-configurator catalogue describe \
  --definition "$definition" \
  --key service.name \
  --output field-details.json \
  --machine
```

### Dotenv Artifacts via `artifact`

Render or validate `.env` format artifacts declared in the definition through the unified `artifact` family (with optional `--format dotenv` format assertion):

```bash
# Validate answers for a declared environment artifact
islamu-configurator artifact validate \
  --definition "$definition" \
  --artifact environment \
  --format dotenv \
  --input "$answers" \
  --machine

# Render the .env file to disk
islamu-configurator artifact create \
  --definition "$definition" \
  --artifact environment \
  --format dotenv \
  --input "$answers" \
  --output ./prepared.env \
  --machine
```

### Artifact Operations

Prepare, validate, diff, and generate application artifacts:

```bash
# Assess an existing configuration before attempting autofill
islamu-configurator artifact compare \
  --definition "$definition" \
  --artifact configuration \
  --input "$existing" \
  --detail findings --limit 16 \
  --machine

# Create a single protected configuration artifact
islamu-configurator artifact create \
  --definition "$definition" \
  --artifact configuration \
  --input "$answers" \
  --output ./prepared-service-2.json \
  --machine

# Prefill answers by ingesting an existing service.json file
islamu-configurator artifact prefill \
  --definition "$definition" \
  --artifact configuration \
  --input "$existing" \
  --output prefilled-answers.json \
  --machine

# Compare workspaces; the same maintained fixture establishes equality
islamu-configurator artifact diff \
  --definition "$definition" \
  --artifact configuration \
  --input "$answers" \
  --baseline "$answers" \
  --machine
```

The following is an **invocation template**, not runnable with the neutral
fixture: `import-definition.json` must declare an import-semantic artifact and
an active required string revision field copied unconditionally to a root
output member. Supply the target's expected digest (or supported `absent`
marker), a compatible private 0.0.1 answer file, and a fresh destination:

```bash
islamu-configurator artifact import \
  --definition import-definition.json \
  --artifact import-spec \
  --input answers.json \
  --output import.json \
  --expected-revision 8f434346648f6b96df89dda901c5176b10a6d83961dd3c1ac88b59b2dc327aa4 \
  --revision-field target_revision \
  --machine
```

This runnable bundle example composes first, preflights all destinations, then
publishes sequentially. It is **not a whole-bundle transaction**; a later failure
can leave a written prefix. `mktemp` gives each rerun a fresh private directory:

```bash
destination=$(mktemp -d "$HOME/configurator-bundle.XXXXXXXX")
islamu-configurator artifact bundle-create \
  --definition "$definition" \
  --artifact configuration \
  --artifact environment \
  --input "$answers" \
  --output "$destination" \
  --machine
```

### Existing-file assessment and recovery

`artifact compare` reports what the supplied file establishes, without inserting
initial values or preparing an answer workspace. Its `assessment` object separates
`compatibility`, `coverage`, `inventory` and `autofill`. Root `completion` describes
execution: a completed comparison can return exit 2 (`changes-required`) or exit 3
(`incomplete`). Standalone comparison always has `preparation: "not-evaluated"`,
workspace readiness `unassessed` and `targetAcceptance: "unassessed"`.

Compatibility is `compatible`, `changes-required`, `incomplete`, `unsupported` or
`invalid-input`. Coverage is `complete` or `incomplete`; inventory is `complete`
or `stopped`; autofill is `eligible` or `ineligible`. `retainedCount` is the number
of available findings, up to 4,096. A complete inventory also supplies exact
`total`; a stopped inventory omits `total` because its retained count is only a
lower bound. A short display page does not make the assessment incomplete.

Use `--detail findings` to retrieve stable classifications and codes with safe
source ordinals and declared schema locations. These are not workspace correction
tokens. Unknown member names and private values are never recovery coordinates.
Declared schema paths may stop at a bounded enclosing ancestor.

For every detail kind (`findings`, `diagnostics`, `coverage`), use the returned
`nextOffset`, not `offset + limit`, and pass `detail.digest` as
`--expected-detail-digest`. Legal offsets run from 0 through retained count,
including a terminal empty page, at most 4,096. Limits are 1–32, default 16.
`returnedCount` can be smaller than requested to preserve the shared 8,192-byte
detail/diagnostic budget within the 65,536-byte receipt. `terminal: true` has
`nextOffset: null`; a nonterminal page always advances. A finding that cannot
fit fails with `detail-item-unencodable`, never an empty repeating continuation.
The digest binds the sanitized assessment, not exact private bytes or authenticity:
two files differing only in private values can have the same digest.

Strict `prefill` remains a separate deliberate operation that creates a restricted
answer snapshot; `check-existing` checks that same adoption path. If comparison
completes but autofill refuses, repair a separate copy and re-run comparison before
prefilling. Keep the original unchanged. `diff` compares byte/projection results,
and `import` prepares revision-bound target output; neither is an alias for compare.
See [Import and compare](import-and-compare.md) for the complete workflow.

### Authoring Maintainer Definitions

Create, validate, compile, and increment setup definition sources:

This is a **Bash authoring workflow template**. Use a fresh local project
directory with an existing `candidates/` subdirectory; do not run it over the
maintained fixtures. `init` allocates a fresh family and writes public source,
`check` is read-only, and `build` writes public runtime JSON. After an actual
source edit, `revise` writes a separate create-only candidate; it does not replace
the original. Inspect/adopt the candidate before building the new revision.
Rerun checks freely; use fresh output paths for changed candidates.

```bash
# Initialize a new maintainer definition
islamu-configurator definition init \
  --project-id example.service \
  --name "Example Service" \
  --application-version 1.0.0 \
  --format yaml

# Check local source admission
islamu-configurator definition check --machine

# Compile canonical runtime distribution JSON
islamu-configurator definition build --machine

# After editing source, create a separately reviewable next revision
islamu-configurator definition revise \
  --output candidates/configurator.next.yaml \
  --machine
```

### Scaffold a Definition from a Static Environment Schema

Use an explicitly selected local `.env.schema` and choose `docker-run` or
`compose`; the source is a declaration, not an answers file. Use only one
source option: `--from-env-schema`, `--from-env-example`, `--from-schema`, or
`--fork-from`. By default (`--on-unsupported fail`), unsupported semantics
refuse the import. `--on-unsupported manual-secret` permits only supported
substitutions with an uninitialized application secret that an operator supplies
later. Neither mode runs plugins, looks up secrets, or imports environment values.

Run this example in a fresh directory. It uses public synthetic data, assumes a
host that supports protected writes for `artifact create`, and never runs Docker
or Compose. `definition describe` shows the generated artifact ID `out-.env`.

```bash
printf '# @public\nBULLETIN_LABEL=review-only\n' > bulletin.env.schema
printf '%s\n' '{"answerContractVersion":"0.0.1","values":{"BULLETIN_LABEL":"Budget $5"},"omitted":[]}' > answers.json

for dialect in docker-run compose; do
  case "$dialect" in docker-run) format=yaml ;; compose) format=json ;; esac
  source="$dialect.$format"
  islamu-configurator definition init --from-env-schema bulletin.env.schema \
    --project-id bulletin --name Bulletin --application-version 1.0 \
    --environment-dialect "$dialect" --output "$source" --machine > "$dialect.receipt"
  islamu-configurator definition check --source "$source" --machine
  islamu-configurator definition build --source "$source" --output "$dialect.runtime.json" --machine
  islamu-configurator definition describe --source "$source" --machine
  islamu-configurator artifact create --definition "$dialect.runtime.json" \
    --artifact out-.env --input answers.json --output "$dialect.env" --machine
done
```

The prepared files each end with LF: `BULLETIN_LABEL=Budget $5` for Docker Run
and `BULLETIN_LABEL="Budget $$5"` for Compose. The schema literal `review-only`
is not an answer; explicit project metadata does not authorize importing
source comments or defaults. Review `envSchemaReport.transformations` in each init
receipt: a `discarded` row records the omitted source literal, with a logical
location and numeric source origin rather than the literal or file path. The
five original classifications are `retained`, `converted`, `advisory`,
`discarded`, and `unsupported`. This report is complete, not an inline
diagnostic preview. If it cannot fit, init fails without creating the source.
Scaffolding and preparation do not establish target acceptance.

### System Doctor

Check environment capabilities, native writer availability, and schema authority:

```bash
# Inspect host capabilities truthfully (exits 0 while reporting missing capabilities)
islamu-configurator doctor --machine

# Require protected-write support explicitly (exits 4 / Blocked if unavailable)
islamu-configurator doctor --require protected-write --machine
```

Plain `doctor` reports whether `protected-write` is available on the current host
without failing simply because an optional host feature is absent; passing
`--require protected-write` enforces the requirement and fails closed with exit
code `4` (`Blocked`) when native protected writes are unavailable. Doctor does
not probe the selected output filesystem, qualify another host, or establish that
target software will accept an artifact.

---

## Machine Contract (`--machine`)

In machine mode, the CLI emits a single JSON object adhering to the `islamu-configurator-command/v0.0.1` schema. It provides deterministic, structured facts about operation results, file publication, validation diagnostics and existing-file assessment.

### 1. Successful Artifact Creation

The JSON examples in this section are **illustrative receipt shapes**, not
captured command results. Digests are stand-ins and counts describe the example;
do not use them as fixture expectations. The generated 0.0.1 schema, not a
documentation excerpt, defines the complete machine contract.

```json
{
  "schemaVersion": "islamu-configurator-command/v0.0.1",
  "invocation": {
    "commandFamily": "artifact",
    "operation": "create",
    "mode": "machine"
  },
  "status": "success",
  "exitCategory": "success",
  "exitCode": 0,
  "dryRun": false,
  "completion": "completed",
  "preparation": "ready",
  "targetAcceptance": "unassessed",
  "cleanup": "completed",
  "delivery": "attempt",
  "diagnosticsTotal": 0,
  "diagnosticsOmitted": 0,
  "detailDigest": "0000000000000000000000000000000000000000000000000000000000000000",
  "diagnostics": [],
  "artifacts": [
    {
      "id": "configuration",
      "kind": "definition-artifact",
      "mediaType": "application/json",
      "digest": "8f434346648f6b96df89dda901c5176b10a6d83961dd3c1ac88b59b2dc327aa4",
      "sensitivity": "restricted",
      "pathIntent": "output",
      "writeStatus": "written",
      "installation": "established",
      "verification": "succeeded"
    }
  ],
  "coverage": {
    "coveredCount": 4,
    "missingCount": 0,
    "detailDigest": "0000000000000000000000000000000000000000000000000000000000000000"
  },
  "readiness": {
    "state": "incomplete",
    "missingCount": 1,
    "blockedCount": 0
  }
}
```

`preparation: "ready"` means local composition succeeded. Root readiness remains
incomplete because host validation is required; `targetAcceptance` remains
unassessed. `written` records installation, not proof of successful verification
or cleanup. Check those independent facts and the process exit. Receipt delivery
is an attempt, not a self-attested acknowledgment by its consumer.

### 2. Incomplete Answers with Diagnostics

For a missing required credential, single-artifact validation returns incomplete
(exit 3). Answer diagnostics use value-free field metadata and typed corrections;
compiler diagnostics instead carry optional public source coordinates.
Prose `message` fields are not part of the diagnostic contract:

```json
{
  "schemaVersion": "islamu-configurator-command/v0.0.1",
  "invocation": {
    "commandFamily": "artifact",
    "operation": "validate",
    "mode": "machine"
  },
  "status": "incomplete",
  "exitCategory": "incomplete",
  "exitCode": 3,
  "dryRun": false,
  "completion": "failed",
  "preparation": "incomplete",
  "targetAcceptance": "unassessed",
  "cleanup": "not-required",
  "delivery": "attempt",
  "diagnosticsTotal": 1,
  "diagnosticsOmitted": 0,
  "detailDigest": "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
  "diagnostics": [
    {
      "code": "value-required",
      "path": "/input",
      "severity": "error",
      "correction": {
        "inputRevision": 0,
        "fieldId": "service.credential",
        "segments": []
      }
    }
  ],
  "artifacts": [],
  "coverage": {
    "coveredCount": 3,
    "missingCount": 1,
    "detailDigest": "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
  },
  "readiness": {
    "state": "incomplete",
    "missingCount": 1,
    "blockedCount": 0
  }
}
```

### 3. Paginated Detail Query

Query detailed coverage or diagnostics on a read-only operation. This
illustrative first page requests `--detail coverage --offset 0 --limit 2` and
returns two of four covered fields; continue at `nextOffset: 2` with the returned
digest, not the requested page size:

```json
{
  "schemaVersion": "islamu-configurator-command/v0.0.1",
  "invocation": {
    "commandFamily": "artifact",
    "operation": "validate",
    "mode": "machine"
  },
  "status": "success",
  "exitCategory": "success",
  "exitCode": 0,
  "dryRun": false,
  "completion": "completed",
  "preparation": "ready",
  "targetAcceptance": "unassessed",
  "cleanup": "not-required",
  "delivery": "attempt",
  "diagnosticsTotal": 0,
  "diagnosticsOmitted": 0,
  "detailDigest": "0000000000000000000000000000000000000000000000000000000000000000",
  "detail": {
    "kind": "coverage",
    "offset": 0,
    "limit": 2,
    "total": 4,
    "retainedCount": 4,
    "returnedCount": 2,
    "nextOffset": 2,
    "terminal": false,
    "digest": "0000000000000000000000000000000000000000000000000000000000000000",
    "diagnostics": [],
    "findings": [],
    "coverage": [
      {
        "id": "metrics.enabled",
        "state": "covered"
      },
      {
        "id": "service.credential",
        "state": "covered"
      }
    ]
  },
  "diagnostics": [],
  "artifacts": [
    {
      "id": "configuration",
      "kind": "definition-artifact",
      "mediaType": "application/json",
      "digest": "44499c22ed7fcfeafe85f36a2351de1769ab7df9ac2456635fca46ef7f56d026",
      "sensitivity": "restricted",
      "pathIntent": "input",
      "writeStatus": "none",
      "installation": "not-applicable",
      "verification": "not-applicable"
    }
  ],
  "coverage": {
    "coveredCount": 4,
    "missingCount": 0,
    "detailDigest": "0000000000000000000000000000000000000000000000000000000000000000"
  },
  "readiness": {
    "state": "incomplete",
    "missingCount": 1,
    "blockedCount": 0
  }
}
```

---

## Exit Codes & Status Categories

The CLI uses standard, predictable POSIX-compatible exit codes:

| Exit Code | Category | Meaning |
| --- | --- | --- |
| `0` | `success` | Operation completed successfully |
| `2` | `validation` | Field/projection constraints failed, or comparison established required changes even with incomplete coverage |
| `3` | `incomplete` | Required answers are missing, or comparison coverage/evaluation is incomplete without known blockers |
| `4` | `blocked` | Privacy/host boundary refused, or the selected inverse is unsupported |
| `64` | `usage` | Invalid command-line arguments or syntax error |
| `65` | `data` | Malformed input/admission refusal, stale detail digest or explicit page-reporting failure |
| `70` | `internal` | Unexpected internal engine failure |
| `74` | `io` | I/O failure (file bounds exceeded, protected write blocked, or stdout broken) |
| `130` | `cancelled` | Operation cancelled cooperatively via `SIGINT` (`Ctrl+C`) or `SIGTERM` |

For advanced authoring and schema guidelines, see the
[Authoring Integration Guide](integrate-your-tool.md),
[bounded patterns](definition-cookbook.md), and [Packaging Guide](packaging.md).
