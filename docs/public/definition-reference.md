---
description: "Current bounded-v0.0.1 definition grammar, explicit answer states, output mappings, and qualification limits."
---

# Current Definition Contract Reference

> **Audience:** Adopters | Integrators
> **Status:** Implemented bounded-v0.0.1; candidate qualification is recorded separately
> **Owner:** Core
> **Last Verified:** 2026-10-28
> **Source Anchors:** `src/Configurator.Core/Definitions/`, `docs/internal/CORE_DEFINITION_CONTRACT.md`, `docs/internal/MAINTAINER_AUTHORING.md`

Use this reference for the implemented bounded-v0.0.1 contract, the
[integration workflow](integrating.md) for adoption, the
[maintainer guide](integrate-your-tool.md) for detailed authoring, and the
[cookbook](definition-cookbook.md) for supported patterns.
The [Definition Standard](definition-standard.md) describes this bounded
contract, not full JSON Schema or qualification of all scenarios and clients.
The [technical conformance profile](../internal/DEFINITION_CONFORMANCE_PROFILE.md)
records admission mechanisms and source-observed limits.
There is no old-format fallback or implicit migration.

## Which document are you editing?

| Document | Current contract |
|---|---|
| Public maintainer YAML/JSON | `$schema: urn:islamu:configurator:authoring:v0.0.1` |
| Public canonical runtime JSON | `schemaVersion: "0.0.1"`, `profile: bounded-v0.0.1`, computed sorted `requiredCapabilities`; no `$schema` |
| Private answer JSON | `answerContractVersion: "0.0.1"`, `values` configuration tree, `omitted` concrete pointers |
| CLI machine result | `islamu-configurator-command/v0.0.1`; authoring/runtime handshake reports `authoringContractVersion: "0.0.1"` and `runtimeSchemaVersion: "0.0.1"` |
| Definition family/revision | Stable family UUID and positive revision bind canonical content; neither is a document-format version |
| Target application version | Exact declared application-version string; not inferred from definition revision or command version |
| Application JSON Schema | Separate bounded scaffolding input, not a Configurator runtime definition |
| Editor meta-schema | Generated structural assistance in the [schema catalog](../../schemas/README.md), not semantic admission |

Definition revision, application version, answer version and command version are
independent. Do not add an editor `$schema` URL to runtime JSON; use editor
associations. Runtime admission recomputes capabilities and rejects a mismatching
declaration. An author cannot declare unsupported features into existence.

## Mandatory and optional source properties

Source is a closed object. Unknown members reject; explicit null is not omission.

| Property | Requirement and omission behavior |
|---|---|
| `$schema` | Required exact authoring discriminator |
| `identity` | Required nonempty family UUID and positive `revision` |
| `project` | Required `id` and `name`; `publisher` defaults to name |
| `applicationVersions` | Required nonempty exact version strings, not ranges |
| `configuration` | Required non-null object schema |
| `outputs` | Required nonempty filename-keyed map |
| `entryPoints` | Optional; defaults to `["setup"]` |
| `presentation` | Optional ordered sections/journeys |
| `deployment` | Optional bounded recipe/component-scope declarations and selector pointers |
| `localization` | Optional base locale and translations; absent means locale `en` |
| `annotations` | Optional bounded inert object |

Project may also carry `description`, credential-free public HTTPS `repository`,
and `definitionLicense`. Store admission is separate from local use.
Initialize identity with `definition init`, preserve the family across revisions,
and use `definition revise` for changed canonical content. Build normally writes
`dist/configurator/revisions/<revision>.json`.

## Deployment context and destinations

The optional `deployment` root is identical in authoring and runtime documents.
It is closed data; it cannot execute launch commands or grant target authority.

| Member | Contract |
|---|---|
| `recipePointer`, `scopePointer` | Distinct root answer pointers to public finite string enums; their `initialValue` values must select one compatible pair |
| `when` | Optional existing predicate; when false, deployment scoping does not apply |
| `components` | 1–64 objects with unique `id`, `title` and optional `description` |
| `recipes` | 1–16 objects with unique `id`, `title`, optional `description`, and 1–16 `scopes` each |
| Scope `id`, `title`, `description` | Unique scope ID within its recipe, public title and optional description |
| Scope `componentIds`, `artifactIds` | Nonempty distinct lists of declared components and eligible destinations; each artifact's consumers must fit the selected components |
| Scope `primaryArtifactId` | Optional artifact from that scope's eligible list |
| Scope `prerequisitePointers` | Optional configuration pointers for requirements not emitted by a destination; at most 1,024 across deployment metadata |

IDs are bounded public identifiers. Titles are at most 256 characters and
descriptions at most 4,096. Existing localization overrides can address these
title/description positions and destination titles. Selector defaults belong
only to the field's `initialValue`; `default` remains descriptive. Unknown or
incompatible selections block preparation and remain correctable.

Scope is derived by Core from the admitted definition and accepted answers.
Eligible projections and explicit prerequisites seed required fields, followed
by activation controls and relevant presence relationships. Unrelated sibling
credentials remain inactive even inside a shared object. Unknown fields,
malformed omissions and resource limits still reject globally. Known inactive
answers can remain in the local workspace for switching back, but cannot enter
effective output. Complete and secret-deferred preparation share this rule.

Artifact/output metadata optionally carries `title`, `description`, `consumerIds`,
`surface` (`process-environment` or `compose-input`) and `environmentDialect`
(`docker-run` or `compose`). A dialect is admitted only for dotenv output;
the surface and dialect must agree. Scope artifact selection cannot add
consumers or bypass the selected scope's remaining requirements. Filenames
remain portable literal names, distinct without regard to case.

Runtime admission computes `deployment.scope` when deployment metadata is used
and the corresponding `environment.docker-run` or `environment.compose`
capability for an explicitly declared dialect. These declarations are checked
again when the canonical runtime document is admitted. Product and schema
versions remain `0.0.1`; changed content still advances definition identity.

## Field properties

The configuration tree replaces the former `fields`/`itemType` vocabulary.
`configuration.properties` holds exact root data names; object `properties` and
array `items` recursively use the same admitted schema grammar.

| Member | Implemented bounded-v0.0.1 rule |
|---|---|
| `type` | `string`, `boolean`, `integer`, `number`, `object`, `array`; nullable form is exactly one base type plus `"null"` |
| `title`, `description` | Optional bounded inert metadata |
| `enum` | Distinct homogeneous typed scalar alternatives; nullable types may additionally include null |
| `const` | Compatible scalar assertion |
| `properties`, `required` | Declared object children and local presence requirements |
| `additionalProperties` | Explicitly `false` or a recursive value schema; untyped `true` rejects |
| `items` | Required recursive schema for arrays |
| `minimum`, `maximum`, `exclusiveMinimum`, `exclusiveMaximum`, `multipleOf` | Exact inclusive/exclusive numeric bounds and positive exact multiple |
| `minLength`, `maxLength` | String Unicode-scalar bounds |
| `minItems`, `maxItems`, `uniqueItems` | Array cardinality and structural value uniqueness |
| `minProperties`, `maxProperties` | Object cardinality bounds |
| `default` | Descriptive public metadata only; never inserted |
| `format` | One of 26 [asserted lexical formats](definitions.md#asserted-formats), checked automatically; never a network check |
| `$defs`, `$ref` | Bounded acyclic local schema references rooted at `configuration`, beginning `#/$defs/`; no remote resolution |
| `oneOf` | 2-16 closed object branches sharing exactly one eligible required scalar discriminator with distinct const values |
| `readOnly`, `writeOnly`, `deprecated`, `examples` | Bounded annotations; `writeOnly: true` raises the secret floor |
| `x-configurator` | Closed extension described below |
| `if`/`then`/`else`, `dependentRequired` | Local object relationships described under Conditions |

The extension admits `sensitivity` (`public`, `sensitive`, `secret`), `initialValue`,
`suggestedValue`, string `notBlank`, `startsWith`, `endsWith`, `urlOptions`, `detail` (`basic`, `standard`, `advanced`),
`guidance`, `secret`, typed enum `choices` (full or partial), `units`, array-object `uniqueBy`
(one pointer or a composite key), `propertyOrder`, `order`, `placeholder`, `defaultText`,
`deprecationMessage`, `widget`, `rows`, `syntax`, `booleanLabels`, `itemTitlePointer`,
`displayRawKey`,
and property `applicableWhen` and `requiredWhen`. `assertFormat` is retired and rejects. Missing sensitivity is conservatively
sensitive; missing detail projects as standard. `choices` annotates enum values
with a label and optional explanation. `uniqueBy` is a concrete item-relative
pointer through required object properties to a non-null string.
`itemTitlePointer` is relative to each row. It must reach a readable public
scalar through public objects. The list and its ancestors must also be public
and readable.

`secret` carries a closed kind/acquisition policy and optional kind-specific
algorithm, encoding, constraints and generation recipe. Presence raises the
sensitivity floor to secret; inherited policy cannot be weakened through `$ref`.
Only local acquisition with an admitted recipe can offer generation. Existing
and issuer values remain manual inputs. Connection strings never generate.
Admission does not imply handler availability: an unavailable validator blocks
readiness with `secret-profile-unavailable`. Hash validation inspects bounded
serialized structure, not the original password or target acceptance.

`private-key` accepts `pkcs8-pem`, `jwk`, and `jwks`. The JWK Set encoding
generates one signing key with a public thumbprint ID and accepts sets with up
to 16 compatible private keys. For RSA, local validation checks consistency
across the private-key members, not that the supplied factors are prime.
The target application owns key selection and rotation.

Use the `choice-cards` widget on scalar enums and `checkbox-group` on arrays
with scalar enum items and `uniqueItems: true`. They suggest an editor; clients
may use a simpler equivalent. Choices do not change validation.

Unknown members, incompatible constraints and invalid public literal metadata
reject. Required property presence does not itself require nonblank text;
use `minLength` or `x-configurator.notBlank` deliberately.

### Literal affixes and URL options

On a string node, `x-configurator.startsWith` and `endsWith` each take a
literal of 1–64 Unicode scalar values. Both must match when present. Comparison
is ordinal: no case folding, Unicode normalization, or pattern expansion.
A nullable string may still be null. These declarations are public metadata;
never put secret content in a literal.

On `format: uri`, `http-url`, or `https-url`, the closed
`x-configurator.urlOptions` object admits:

| Member | Effect |
|---|---|
| `allowedSchemes` | A closed list of 1–16 distinct ASCII scheme names without the colon. Names and comparisons are case-insensitive; case-only duplicates reject. |
| `noTrailingSlash` | When `true`, rejects a literal `/` at the end of the raw path. An empty path, a percent-encoded slash, and slashes in the query or fragment do not count. |
| `allowNoHost` | When `true`, permits a hostless `uri` only for an explicitly listed scheme. `http`, `https`, `ws`, `wss`, and `ftp` still require a host. |

With URL options present, a host is required unless the explicit exception
applies. A nonempty authority must contain a host and optional valid port,
not credentials or encoded host characters. Options cannot make a value
pass its base format or change the rules for public guidance URLs. Nothing is
resolved, rewritten, fetched, or executed. A hostless form such as `urn:name`
is checked as text; acceptance says nothing about its meaning to the target.

### Exact names and references

`FieldDefinition.Name` is the exact root data key. Its bounded metadata
`Id` is not an answer key or target path. Representable names retain their ID
except the reserved `f-` namespace; other names, including names starting `f-`,
receive `f-` plus a full SHA-256 over the domain-separated escaped root pointer.
No NFC normalization or case folding changes data identity.

References are closed `{scope: root|item, path: <RFC6901 pointer>}` objects.
Empty pointer selects the context root; `/` selects the empty-name property.
Escape `~` as `~0` and `/` as `~1`; decode once. Dots and asterisks are literal
characters. Array indices are canonical nonnegative decimal tokens without
leading zeroes; `-` is not an existing item. Item scope requires an admitted
repeat context and never means an implicit global search.

Names preserve case, empty names, Unicode composition and punctuation.
`A`, `a`, `a.b`, and a nested `/a/b` are different locations. Exact duplicate
members, invalid UTF-8, unpaired surrogates and malformed pointer escapes reject.

### Sensitivity and public metadata

`x-configurator.suggestedFrom` declares an inert suggestion with exactly one
of `pointer` or `expression`, and optional `when`. No other members are accepted, and it cannot
coexist with `suggestedValue`. Source predicates may be named or inline;
runtime definitions contain lowered ASTs. Presence derives
`values.suggested-from` exactly.

The source and destination must be statically named scalar leaves. Source
nullability and values must fit the destination: finite enum/const domains are
checked value by value; otherwise lengths, numeric bounds, exclusivity, exact
multiples, asserted formats, `notBlank`, affixes and URL options must prove containment. Integer to
number is permitted. Dynamic coordinates, variants, containers, generated-secret
endpoints, overlapping paths, cycles and reduced effective sensitivity reject.
Unknown formats remain runtime annotations; unsupported `pattern` still rejects.
Use a single collected field with `copy` projections for truly shared facts.
Suggestion links express independently editable facts and supply no answer.

For example, `{"op":"derive","expression":{"op":"upper","operands":[{"op":"ref","reference":{"scope":"root","path":"/region"}}]}}`
writes the uppercase region to an output, without changing its answer. The same
`expression` on a suggestion supplies a candidate only for explicit adoption.
Use `literal` with a scalar `value`, or `ref` with a statically named root
reference. `concat` accepts up to 16 scalar operands; `lower`, `upper`, `slug`,
`url-host` and `url-origin` take one text operand. The root result must be text.
Slug uses ASCII letters and digits and collapses separators to hyphens; URL
operations accept only absolute hierarchical URLs without credentials.
Limit each expression to 32 nodes, depth 8, and each intermediate/result to
8,192 UTF-8 bytes. Data and guard dependencies inherit their ancestors’ protection;
an implicitly classified destination is raised, and a declared weaker sink rejects.
An output containing a derivation is not an import mapping.

Definitions, examples, titles and choices are public. Never embed private answers.
Private ancestors prevent public descendants from admitting private literal
metadata, and protected descendants raise a container's effective sensitivity.
Public `default`, `initialValue`, `suggestedValue`, examples and const metadata
must satisfy the applicable privacy and value rules. Do not lower sensitivity
to make initialization convenient. Credential intent never lowers sensitivity.

Every answer-derived artifact is restricted even when all fields are public.
Browser answers remain transient; secret entry needs per-workspace consent.
Deliberate browser export is not native protected-save certification.

## Presence, defaults, and requiredness

The private envelope has exactly `answerContractVersion: "0.0.1"`, object `values`,
and array `omitted`. Values use exact data names, not metadata IDs. Omission
pointers are distinct concrete locations; supplied/suppressed conflicts and
overlapping suppressions reject atomically.

| State at an applicable location | Effective result |
|---|---|
| Supplied value, including false, zero, empty string/container | Preserve and validate |
| Supplied null | Present only under a nullable schema |
| Explicit omission | Missing; suppress initialization |
| Never supplied with eligible `initialValue` | Use admitted initialization |
| Never supplied without initialization | Missing |
| Reset | Remove override and omission; initialization becomes eligible again |
| `suggestedValue` | No change until deliberately adopted |
| Standard `default` | No inserted value |
| Absent container with an initialized child | Container stays absent |
| Present container with never-supplied children | Resolve eligible child initialization recursively |
| Inapplicable location | Exclude from effective validation and output |

Required descendants do not instantiate an absent optional object. Null is
different from omission. Required empty strings are valid unless a separate
assertion rejects them. Core owns effective-value resolution for validation,
drafts and composition; clients must not invent required containers or answers.

Integers use signed Int64. Numbers use exact bounded decimals (at most 28
significant digits after redundant zero removal, scale at most 28, explicit
exponents -28 through 28). Out-of-domain values reject without rounding.
String length counts Unicode scalars, not UTF-16 code units.

### Conditions

`x-configurator.applicableWhen` is supported on declared properties, including
properties within array rows, not the configuration root. Predicates use `exists`,
`equals`, `notEquals`, `in`, `all`, `any`, `not`; leaf predicates use scoped
root references, including declared nested paths, or `item` references within
an array row. An item reference resolves only against its current row.
Comparisons use typed values;
`in` uses nonempty `values`. Compounds use nonempty `operands`; `not` takes one.
Unknown references and applicability cycles reject.

`contains` tests a scalar `value` in an array. `containsAny` and `containsAll`
test a nonempty `values` list of up to 256 literals against a scalar array.
`gt`, `gte`, `lt`, and `lte` compare numeric values as decimals. `equalsRef`,
`notEqualsRef`, `ltRef`, and `lteRef` take `reference` and `otherReference`
of the same admitted type. The ordered forms require numbers.

`x-configurator.requiredWhen` uses the same predicate grammar on a named object
member: the member is required while the predicate holds and it is collected. It
cannot be combined with listing the member in `required`, and it is rejected on
the configuration root, array items, map values and branches. An object that is
not required is an optional group: present means included, and its members'
`required` lists apply only then. `initialValue: {}` opens such a group by
default even when it holds protected members, because it supplies none of their
values; explicit omission leaves it out. A missing or deferred nested member
leaves only that member undecided, never its answered siblings.

Missing controllers make leaf predicates false; valid present null counts as
existing. Invalid or secret-deferred controllers propagate unknown, never a
guessed active branch. Boolean composition preserves unknown unless a decisive
false (`all`) or true (`any`) settles it.

At every object, `if: {required: [controller]}` with
`then: {required: [dependent]}`, optional `else: {required: [...]}`, and
`dependentRequired` are supported. The guard may also declare
`properties: {controller: {const: value}}` or a nonempty typed `enum`.
As in JSON Schema, a guard property absent from the object does not fail its
property assertion; use guard `required` when absence must select the else branch.
Names must identify locally declared properties. These assertions
validate relationships, not visibility; mutual dependencies are permitted.
They do not add activation edges. Arbitrary conditional subschemas remain outside
this bounded subset. Recursive maps, discriminated variants, exact numeric
assertions and unique items use the same validation owner.

Use `x-configurator.constraints` to assert relationships after an active,
present object has settled. Each rule has a unique `id` and an `assert`
predicate. Optional `when` limits enforcement to the condition that makes the
rule relevant. `targets` identifies up to 16 declared root pointers for
correction; `title` and `message` provide public, localizable guidance.
`severity` defaults to `error`; a `warning` is visible without blocking
preparation or import. Constraints do not change which fields are collected.
Inactive objects are skipped, and unresolved inputs do not produce guessed
relationship failures. Each object supports up to 32 rules, and the admitted
definition supports up to 256; rules at a local `$ref` site add to the
referenced object's rules.

Definition parsing also retains bounded public schema positions with numeric
source spans. Errors identify a known enclosing schema position, not an unknown
assertion key, raw scalar, reference value or filesystem path. Literal values
and private answer trees are not indexed. Source positions are definition-only
metadata and do not change canonical identity. Client correction coordinates
separately distinguish declared properties, row indices and map-entry ordinals
and are bound to the current answer revision; client generation checks remain
necessary.

## Presentation and guidance

Presentation uses `defaultJourney`, optional `navigation` (`wizard`/`sections`),
`sections` with concrete (possibly nested, such as `/server/domain`) `pointers`,
and `journeys` with ordered section IDs. Sections and journeys may set `detail`
and `applicableWhen`; sections may hold up to 32 collapsible `groups` (`id`,
`title`, `description`, `pointers` within the section, `detail`, `applicableWhen`,
`collapsed`).
IDs are bounded lowercase kebab-case; titles and optional descriptions are inert.
Layout/detail never changes validity or grants presets. Consumers must keep
applicable required/error work reachable; a metadata declaration is not proof
that every client has qualified that experience.

Use optional `presentation.outputSelector` when a public root string enum chooses
the output task. Set `pointer` to that setting's exact JSON Pointer (nested settings
need required, unconditional public parent objects) and list
`options` in display order. Each option declares its enum `value`, human `title`
and nonempty `artifactIds`. Options must cover every enum value exactly once,
with at most 64 options and 64 artifact references each. Referenced artifacts
must have a root equality condition on that setting and value. Conditional,
nullable, protected or read-only selector fields reject. The metadata does not
supply answers: use `x-configurator.initialValue` for a benign fresh-workspace
choice; deliberate values and explicit omissions still win.

Options may include a public `description` (2048 characters) and ordered
`nextActions` (at most 63). Each action has an existing, different `targetOption`,
`title` (128), optional `description` (2048), optional `proposedWhen`, and optional
`priority`: `recommended`, `available` (default), or `optional`. Targets cannot
repeat within an option. Navigation cycles are allowed; metadata never navigates,
copies values, executes commands or grants target acceptance. Consumers order
qualifying proposals by priority, then authored order. Single-option and
simultaneous-output definitions need no follow-up declarations.

Authoring accepts inline conditions or named predicate references in
`proposedWhen`; runtime contains only lowered predicates. Nonempty action lists
require `presentation.next-actions`; absence and empty lists do not. Translate
existing text through numeric paths such as
`/presentation/outputSelector/options/0/nextActions/0/title` and the corresponding
description path. Option values are not localization array indices.
Post-export guidance and reviewed value transfer remain planned client behavior.

`x-configurator.tags` accepts up to 16 distinct lowercase ASCII slugs, each
1–32 characters, using letters, digits and single internal hyphens.
Canonical definitions sort the slugs ordinally. Tags are public discovery
metadata, not Store labels, activation rules, or permission to omit a field.
A tag on a nested node selects its containing top-level field for CLI views.

**العربية:** تقبل `x-configurator.tags` ما يصل إلى 16 وسماً مختلفاً،
بطول 1–32 محرفاً لكل وسم، من الحروف اللاتينية الصغيرة والأرقام والشرطات
الداخلية المفردة. تستخدم الوسوم للبحث والعرض فقط؛ ولا تغيّر قواعد التحقق.

`x-configurator.guidance` accepts optional instructions (4096 characters), up to
four static HTTPS links and sixteen distinct search terms. Instructions support
plain-text multiline technical punctuation, not executable markup or templates.
Links are credential-free, have no query, may include fragments, and are opened
deliberately without answer interpolation or automatic fetching.

Secret policies establish a secret string context and permit `local`, `existing`
or `issuer` acquisition. Only a local policy with a generation recipe enables
eligible operations. Connection strings have no generation recipe. Password,
opaque-token, symmetric-key, private-key, password-hash and digest profiles
admit their own bounded constraints; algorithm and encoding are explicit where
applicable. Ordinary secret strings remain appropriate when the target format
is unknown: inventing an encoding would reject otherwise valid issuer values.
Local format checks never authenticate a credential or establish target acceptance.

Localization currently
admits a `defaultLocale`, translations, direction and pointer-keyed overrides
of existing public text. The recorded English/Arabic native and RTL Browser
exercises qualify those observations only. Broader localization policy,
translation quality and unexercised cross-client behavior remain followups.

Shared editing projects these overrides over the admitted schema without changing
answer values. Locale selection uses a declared locale and explicit `ltr`/`rtl`
metadata, with base-text fallback. Equal choice labels still select distinct typed
enum values by ordinal. Suggestions require an explicit adoption action; clearing
a value suppresses initialization, while reset restores eligibility. Adding an
empty row does not invent required child containers: supply those containers
deliberately before entering their children.

## Client capabilities

Admission computes `requiredCapabilities` from actual schema, value, predicate,
relationship and projection features. Canonical runtime JSON records the sorted
set; unsupported mandatory semantics must be refused before collecting answers.
Optional layout can degrade only to reachable neutral presentation.

| Surface | Current capability evidence boundary |
|---|---|
| Core | Admitted recursive grammar, values, predicates and projection semantics |
| Shared editing | Nullable values, typed map/variant traversal, deliberate enum/suggestion/reset actions, safe revision-bound corrections and inert locale metadata |
| CLI | Machine 0.0.1 discovery, diagnostics and explicit secret operations; [current Linux x64 qualification](../internal/OPERATIONS.md#schema-driven-secrets-qualification-2026-11-02) has a recorded package identity |
| Desktop | Recorded Linux x64 X11 native scenarios; see the scoped support index |
| Terminal | Recorded published Terminal process exercises; Desktop X11 scenarios are not Terminal qualification |
| Browser | Published AOT application: real desktop/mobile, RTL, offline and custody exercises |

This is qualified pre-release scope, not every scenario, accessibility path,
package or physical host. Shared editing alone does not prove rendered support.
Keep indispensable guidance in plain text and qualify the clients selected for
your integration. New hosts and assistive technologies remain unqualified.
Use the [support index](../internal/STATUS.md) to distinguish implementation,
package admission and actual-surface evidence. The version table above is the
current lookup; historical receipts retain their original versions.

## Outputs and import

Outputs require `format`: `dotenv`, `json`, `yaml`, or `markdown`. Optional
`targetUpdateMode` is `unspecified`, `create`, `merge`, `replace`, `import`,
`reconcile`, `generationOnly`; `restartRequirement` is `unspecified`, `none`,
`process`, `deployment`. Both default to `unspecified`. They are advice, not
target acceptance, apply permission or filesystem authority.

In authoring sources, `bindings` values may be a JSON Pointer string, a
`{ "literal": value }` constant or an explicit `{ "scope", "path" }` reference.
Object bindings can add `when`; `{ "from": "/path", "when": ... }` guards a
root copy. Draft preparation withholds an artifact when a binding guard
depends on an undecided value. Strict import refuses a guarded mapping when it
cannot establish the input context needed to reverse it.
`includeBindings` reuses the bindings of other outputs (dotenv with dotenv, JSON
with YAML) before your own, `bindObject` binds every member of a configuration
object by key (with `only`, `except` and, for JSON or YAML, a `target` pointer),
and an output `when` predicate prepares the file only while it holds. Root
`predicates` name reusable conditions, referenced as
`{ "op": "predicate", "name": "..." }` anywhere a condition is accepted; they
must be acyclic and at most 16 references deep. Localization keys may address a
choice by value, for example
`/configuration/properties/mode/x-configurator/choices[value=LOCAL]/label`, so
translations stay attached when choices are reordered. All of these compile to
the same bounded runtime projections and conditions.

For dotenv outputs, `environmentDialect` selects `docker-run` or `compose`.
Every dotenv output referenced by a deployment scope must declare both its
`surface` and `environmentDialect`; no destination syntax is inferred from its name.
Docker files contain literal assignments; Compose files escape values for
Compose interpolation. Supply the destination's actual dialect when importing
or editing its file. Empty strings remain empty assignments. Bare names that
inherit host values, unresolved interpolation, control/multiline values and
case-insensitive duplicate keys reject. Destination keys may contain ASCII
letters, digits and underscores and start with a letter or underscore.
These files are data for the declared consumer; they must not be sourced as
shell scripts. Docker daemon and target application acceptance remain separate
qualification steps.

Choose `bindings` or `projection`, never both. Dotenv binding keys are literal
environment names; values are scoped references to compatible non-null scalars.
JSON/YAML binding keys are concrete target pointers; `/server/port` constructs
that target object path, whereas `/server.port` uses one dotted key. Overlapping
target pointers reject. Without mappings, JSON/YAML copy the effective tree;
dotenv and Markdown need explicit mappings/projections.

Projection operations are `literal`, `copy`, `omit`, `index`, `object`, `list`,
`repeat`. Copies/repeats use scoped references; item scope exists only inside
repeat. Output bounds remain in force. Dotenv requires non-null scalar members;
Markdown requires a list of non-null strings. Admission checks the declared
result shapes before collecting answers: incompatible scalar/object/list
Markdown projections reject, and nullable repeat sources reject because a valid
null is not iterable. Item-scoped `when` uses the same typed predicate kernel
inside repeats. Explicit omissions remain omissions, not null values.
Successful admission is not proof of every runtime byte limit or target's own acceptance.

Existing-file import is narrower than generation. See the
[current import contract](../internal/IMPORT_COMPARISON.md) for supported
inspection and strict-autofill mappings, including proved structural literals,
fixed lists and one-to-one repeats. Nested object targets reconstruct exact
source paths; whole typed-map copies retain declared dynamic entries; dotenv
scalar text recovers its declared type. Ambiguous mappings, filtered/hidden
values, overlapping source assignments and unsupported conditions refuse.
Comparison may report unaccounted input; strict autofill rejects it and
nonreplaceable conflicts atomically.
Provenance-owned default replacement does not reset explicit omissions; reset
those deliberately before importing. Partial prefill is not complete readiness.

Drafts defer genuinely missing secret leaves, never malformed supplied values.
Unresolved secret-dependent outputs are withheld; completion locations identify
remaining work. A missing secret used by an item predicate remains unknown, not
false; independent row copies can still be prepared. These concrete deferred
locations are transient Core control metadata, never another stored answer tree.
Draft output is not a complete accepted artifact.

## JSON Schema import

Scaffolding accepts recursive constrained items, typed maps, nullable scalars,
typed enums, closed discriminated branches and the corresponding numeric,
length, cardinality and uniqueness assertions. Supplied local reference
expansion remains offline and bounded; remote/dynamic/cyclic references and
resource rescoping reject.

The result and refusal expose immutable `Transformations`, replacing difference
strings. Each entry has a classification (retained, converted, advisory,
discarded or unsupported), a stable code, public schema pointer and document
ordinal, never a filesystem path or raw scalar. Defaults/examples are discarded
and reported; format/readOnly/deprecated remain advisory annotations, not
initialization or permissions. Collected leaves remain sensitive unless secret.
Structural containers and supplied public constants are explicitly classified
public with conversion records; writeOnly ancestry never lowers, and protected
descendants still raise effective classification.

A standalone null schema becomes a nullable scalar restricted to enum `[null]`,
with a conversion record. Numeric-domain differences and the profile's nullable
provider domain require `--accept-bounded-semantics`: the profile admits null
outside branch selection, unlike a JSON Schema oneOf of object-only branches.
General unions/composition, regex and unsupported assertions reject even with
acknowledgment. Compilation is not target-validator equivalence.

## Bounds and verification limits

Source ceilings remain 4 MiB aggregate bytes, depth 32, 4096 entries per container,
65536 nodes, 65536 scalar characters and 1 MiB aggregate scalar characters.
Definitions cap root properties at 1024 and outputs at 64; presentation caps
sections at 64 and journeys at 16. Import has stricter reference/expansion limits.
YAML is bounded JSON-shaped data: tags, anchors, aliases, directives, merge keys,
multiple documents and non-string resolved keys reject.

The [support index](../internal/STATUS.md) links dated example-freshness and
actual-surface records. Their exact counts and reviewed identities belong in
those records, not in this property reference. A prose correction does not
renew runtime qualification.

General assertions outside the bounded grammar, application-version ranges,
target acceptance, other hosts, assistive technologies, stakeholder/usability,
translation quality and scholarly proof remain unqualified followups. Exact
application strings remain the only version-selection contract. Neither the
examples nor the qualified client exercises close those gaps.
See the [Core contract](../internal/CORE_DEFINITION_CONTRACT.md) and
[maintainer contract](../internal/MAINTAINER_AUTHORING.md) for mechanisms.
