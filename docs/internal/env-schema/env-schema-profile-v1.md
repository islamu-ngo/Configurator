# `.env.schema` for ISLAMU Configurator — reference edition v1

> **Audience:** Contributors | Integrators | AI agents
> **Kind:** Proposal
> **Status:** Reviewed design reference; not implemented or released
> **Owner:** Core
> **Last Verified:** 2026-12-03
> **Source Anchors:** `src/Configurator.Core/Definitions/Admission/DefinitionAdmission.cs`, `src/Configurator.Core/Dotenv/DotenvCodec.cs`, `src/Configurator.Presentation/Workspace/PresentationWorkspace.cs`

An `.env.schema` describes environment keys. It is not the operator's answers,
the final `.env` file, or permission to look up a credential. Use this packet
to decide what Configurator should do with a file without installing Varlock,
fetching a schema, or consulting a discussion thread. For what works **today**,
see the [implemented definition profile](../DEFINITION_CONFORMANCE_PROFILE.md).

**What v1 means:** the first edition of this **local reference**, grounded in
the r2 interoperability plan. It is not an upstream language version, a product
version, or a marker to write into an `.env.schema`. Product schemas remain
in the [generated schema catalog](../../../schemas/README.md). Nothing in this
directory is loaded by a client or included in a Store release.

| If you need… | Read locally |
|---|---|
| An actual declaration file | [Public, optional and private fields](operator-fields-v1.env.schema) |
| A deliberately unsupported file | [Static refusal example](refused-import-v1.env.schema) |
| Expected results, not just syntax | [Reference cases v1](env-schema-cases-v1.json) · [JSON Schema for the case file](env-schema-cases-v1.schema.json) |
| Design rationale, standards and source identities | [Interoperability RFC and source register v1](env-schema-rfc-v1.md) |

## What survives admission

The syntax layer associates comments, key declarations and `@` directives;
it does not define the behavior of a secret manager, target application, or
individual decorator. The following decisions are **Configurator's proposed
profile**, not claims about every implementation of `@env-spec`.

| Input question | Decision for this profile |
|---|---|
| Which key is this? | Preserve the declared spelling. Use an ASCII letter or underscore first, then ASCII letters, digits or underscores. Do not repair names, merge duplicates or allow keys that collide in the selected destination dialect. |
| Where do directives apply? | Root controls belong in the file header; an attached item directive applies to that item. A divider separates header from items. Blank lines can break attachment. Reject ambiguous attachment and conflicting singleton controls. Headings are descriptive, not policy scopes. |
| Is there a value? | An empty right-hand side in the **schema** is absent; a quoted empty string is an explicit empty literal. Preserve that distinction for requiredness and loss reporting. Neither a descriptive default nor a secret literal becomes an operator-supplied answer. Do not treat source text as a dotenv values import. |
| Is an answer required? | With no root setting the default is required. `@defaultRequired=false` makes it optional; `infer` distinguishes an absent/empty literal from a nonempty one (including `0` and `false`). An item can require or relax presence explicitly. Defaults apply to that file only. Refuse inference whose meaning cannot be determined statically. |
| Is it safe to display? | An unmarked file defaults to sensitive. `@defaultSensitive=inferFromPrefix(PUBLIC_)` makes exact prefix matches public by default; other keys remain sensitive unless explicitly public with no higher floor. Root/item policy cannot declassify a protected parent, input, guard or resolver. `@internal` is not an output binding. |
| Which metadata is public? | Reviewed public guidance, bounded links, inert tags and deprecation flags may be retained. Remove private literals, examples, comments and resolver arguments. A direct, unreviewed local open suppresses descriptive text/default literals even for public fields. `@public` is not a license to publish arbitrary file contents. |
| Can the declared type be enforced? | Strings, booleans, numbers, static enums, bounds and specific formats can map **only when enforcement matches**. Check constraints as well as type names. Do not silently drop URL restrictions, convert duration units, repair invalid URLs, or coerce a dynamic enum to the values observed once. Disclose a narrower date/domain profile; refuse if it cannot represent the requirement. |
| Can one key represent a collection? | Allowed only with an explicit reversible mapping. A record or JSON-mode array becomes compact, one-line JSON. A delimiter-mode scalar list must round-trip without guessing separators or empty elements. Reject duplicate decoded map keys before converting to a dictionary. |
| What about expressions and secrets? | Declared references and bounded string operations may lower to Core only if types, omission and sensitivity survive. Suggestions require adoption. Known single-key lookups default to refusal; explicit manual-secret mode requests only the **application value**, never provider credentials. Only equivalent random recipes meeting the entropy floor may map. |
| What causes complete refusal? | Unknown semantic directives, executable plugins, shell evaluation, arbitrary regex, undeclared/remote imports, unresolved required output semantics, and resource exhaustion. Inspect the entire bounded source **before** applying `pick`/`omit`. No partial candidate; expose a stable code and safe location, not the offending text. |

For each retained item or loss, the proposed review output uses one of
`retained`, `converted`, `advisory`, `discarded`, or `unsupported`. A presentation
hint can be discarded with disclosure; a constraint required for correctness
cannot be discarded to obtain a successful build.

### Static wire subset

- Separate root controls from items with `# ---`. `@currentEnv=$APP_ENV`
  references a declared string input, not a process variable. `@when(...)`
  combines `eq`, `and`, `or`, `not`, `isEmpty` and `forEnv`; `isEmpty` is true
  for known absence or empty text and remains unresolved for an undecided input.
- An unquoted `$KEY` or a supported bounded string call such as `concat` or
  `upper` can become a derived output, not a prefilled answer. References must
  resolve to declared input fields; output-to-output references, internal
  inputs used as data, and unsupported operations refuse.
- `@type=array(items=boolean,encoding=json,maxItems=2)` and
  `@type=record(values=boolean,encoding=json,maxProperties=2)` retain their
  typed children and bounds. `encoding=delimiter` requires a scalar array
  and a quoted literal `separator` of 1–16 UTF-8 bytes. Ambiguous values
  refuse instead of changing the separator or inventing an escape.

## Three ways to use one declaration

| Intended use | What the caller supplies | What the caller may receive |
|---|---|---|
| Scaffold an authored project | Local schema, maintainer-owned identity, metadata review and output dialect | One editable authoring source and loss report; normal admission before release. Never overwrite an existing output. |
| Open for one local setup | Explicit single file and dialect; per-workspace consent for private input | An ephemeral preparation model. No fabricated publisher/revision, registry entry, share link, retained answers or automatic upgrade. Reopening identical bytes does not restore consent. |
| Compose native source fragments | A local Configurator project root with declared relative inputs and a named dotenv output | One admitted canonical JSON for delivery. Only the native reader captures and rechecks the bounded closure; Browser does not crawl it. An env-spec `@import` is **not** a native include. |

All three share Core's intended semantics. The outer dotenv codec, not the
schema parser, owns the bytes. A missing optional answer emits **no line**.
A supplied empty string emits an empty value in the selected dialect; a
missing required answer blocks complete output. `docker-run` must not inherit
a value from the shell through a bare key. `compose` must not interpolate a
literal dollar in an answer. “Prepared” is not “verified by the target.”

## Reading the worked cases

The first example uses a header to make requiredness explicit by field.
`BULLETIN_LABEL` has an explicit empty descriptive literal. `BULLETIN_MODE`
is a public, required static choice. `DISPATCH_CREDENTIAL` is a private,
optional application value with **no** example answer. The two positive cases
supply their own public answers. Compare their complete, sorted UTF-8 output,
including the final LF: only the destination encoding changes. The refusal
case has a local-looking import on purpose: even a harmless-looking path does
not grant file-reading authority. No case needs Docker, a daemon or a network.

The [case schema](env-schema-cases-v1.schema.json) checks the structure of
**these JSON expectations**, not the text grammar of `.env.schema`. They are
independently authored design examples, not upstream fixtures, a full
conformance suite, or proof of a functioning importer.
