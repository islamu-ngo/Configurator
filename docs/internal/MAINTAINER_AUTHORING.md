# Maintainer authoring contract

> **Audience:** Maintainers | Contributors | AI agents
> **Status:** Current bounded-v0.0.1 contract; package and host qualification is recorded separately
> **Owner:** Core
> **Last Verified:** 2026-11-24
> **Source Anchors:** `src/Configurator.Core/Authoring/`, `src/Configurator.Core/Composition/CompositionSourceLocation.cs`, `src/Configurator.Core/Authoring/Parsing/DefinitionSourceCodec.cs`, `src/Configurator.Cli/Execution/Handlers/Definitions/CliDefinitionHandlers.cs`, `schemas/configurator-authoring.schema.json`

## Source and admission

The discriminator is `$schema: urn:islamu:configurator:authoring:v0.0.1`.
Required roots are `identity`, `project`, `applicationVersions`, `configuration`
and `outputs`; optional roots are `entryPoints`, `presentation`, `localization`,
`annotations`. Unknown members reject. No older source format is an alternate parser path.
The [public reference](../public/definition-reference.md) and
[standard](../public/definition-standard.md) project the implemented bounded-v0.0.1
contract. Use the [integration workflow](../public/integrating.md) for adoption,
the [cookbook](../public/definition-cookbook.md) for supported patterns, and the
[technical conformance profile](DEFINITION_CONFORMANCE_PROFILE.md) for detailed
admission mechanisms and limits.

`DefinitionAuthoringCodec.ParseJson/ParseYaml` snapshots bounded exact-key source.
`DefinitionAuthoringCompiler.Compile` builds the runtime envelope, expands output
mappings, then calls `DefinitionCodec.AdmitCompiled`. That owner computes
`profile: bounded-v0.0.1` and sorted `requiredCapabilities`, and finishes through
public runtime admission. Runtime parsing verifies the computed set rather than
trusting authors. No second evaluator or general JSON Schema validator exists.

`DefinitionSourceCodec` selects source by the exact `$schema` discriminator
or runtime by `schemaVersion: "0.0.1"`. Conflicting/unknown discriminators reject;
there is no parser fallback. Public source, runtime, private answer and command
formats are separate but share the fixed development version `0.0.1`. Private answers use `answerContractVersion: "0.0.1"`;
the [CLI contract](CLI_CONTRACT.md) owns the separate command envelope, and
both check/build handshake version fields contain the string `0.0.1`.

Lint shares the source admission path and adds bounded warnings without
publication. Schema discovery returns built-in public documents only; it runs
before authoring-file authority. Precise compiler spans and revision-bound
correction tokens are serialized through the CLI sanitizer, not exception text.
See [the machine contract](CLI_CONTRACT.md) for paging, digests and location bounds.

Project requires `id` and `name`; publisher defaults to name. Optional description,
credential-free public HTTPS repository and definition license are distribution
metadata, not trust. Family is a nonempty UUID; revision is positive. Compilation
never allocates or advances identity. Versions are exact strings; entry points
default to `setup`. Locales derive from localization or default to `en`.

The CLI's public-source adapter uses `BoundedFileInput` for worker-owned bounded
open/stat/read (4 MiB per file). Empty input, changed length and oversize yield
`definition-source-bound`; errors reveal neither content nor private paths.
The adapter returns caller-owned bytes after clearing bounded storage. Shared
acquisition does not give handlers ambient filesystem or private-import authority.

## Fields and projections

`configuration` is a non-null object schema. Objects explicitly choose
`additionalProperties: false` or a typed recursive map schema; arrays require recursive `items`.
`properties` keys are exact names. Types are string, boolean, integer, number,
object and array; nullable type is exactly one base type plus `"null"`.
Enums are typed homogeneous scalar values, optionally including null for a
nullable type. Inclusive/exclusive numeric bounds, exact multipleOf, scalar
length, item/property cardinality, uniqueItems and scalar const are admitted.
Closed discriminated provider branches and acyclic configuration-root local
references are supported. The 26 registered formats are asserted automatically;
authoring sources reject unknown format tokens and `assertFormat` is retired.

`x-configurator` admits sensitivity, initialValue, suggestedValue, suggestedFrom, notBlank,
uniqueBy, applicableWhen, requiredWhen, detail, guidance, secret, choices, units, propertyOrder, order,
placeholder, defaultText, deprecationMessage, widget, rows, syntax, booleanLabels,
itemTitlePointer and displayRawKey. Omitted titles and choice labels humanize
(`PUBLIC_BASE_URL` shows as `Public Base URL`); `choices` may stand alone (the
compiler synthesizes `enum`) or annotate a subset of `enum`. Authored mapping order
is preserved. Root `predicates`, value-keyed choice localization, section `groups`,
nested pointers and concise output bindings (`includeBindings`, `bindObject`,
string paths, literals, output `when`) are described in the
[Core definition contract](CORE_DEFINITION_CONTRACT.md#authoring-lowering).
Run `definition lint --quality --strict` before release so warnings fail closed
with `CliExitCode.Data`. Give every statically or conditionally required leaf
(including required properties inside optional objects, `requiredWhen` leaves,
and `if`/`then`/`else`/`dependentRequired` targets) a description or guidance,
every secret (required or optional) an acquisition policy or instructions, every
asserted lexical format a concrete example or hint, every declared `enum` choice
a distinct non-empty `x-configurator.choices` explanation, and split dense
sections (`> 12` statically required leaves) into `groups`. Review English and
Arabic rendering at narrow viewport widths as well as the machine findings.
Public initial/suggested/default/example/const metadata must pass privacy and
value admission. Private ancestors prevent literal-value leakage through public
leaves; protected descendants raise effective container sensitivity.
Missing sensitivity remains sensitive. Unknown members, invalid constraints,
reference errors, cycles and resource overflow reject with value-free codes.

Prefer one collected fact and multiple `copy` projections for shared data.
Independently editable destination scalars may instead declare the closed
`suggestedFrom` object: required `pointer`, optional `when`, no other members.
It cannot coexist with `suggestedValue`. Source `when` accepts named or inline
predicates and lowers to runtime AST. `values.suggested-from` is derived exactly
when a link is present. Statically resolved endpoints, scalar-domain containment,
ancestor sensitivity floors and a bounded acyclic link graph are admission
requirements, not evidence that a source answer is currently usable.
`definition lint --quality` reports structural workflow metadata gaps; it never
infers semantic equivalence from labels or requires authors to invent links.
For selectors with multiple options, `output-option-missing-description`
identifies absent option descriptions and `output-selector-missing-next-actions`
identifies an entirely absent follow-up graph. Both are advisories: independent
tasks may intentionally have no follow-up relationship.
Consumers must accept the added advisory codes and the existing bounded-report
Data outcome if additional findings exhaust the report budget.

Typed `secret` metadata establishes a secret sensitivity floor. Local `$ref`
overrides cannot downgrade that floor or replace a conflicting secret policy.
Standard string bounds and the typed policy constrain both entered and generated
values. Secret generation is an explicit local operation; admission never runs a
KDF or contacts a credential issuer. See the [cryptography contract](SECRET_CRYPTOGRAPHY.md)
for exact encodings, algorithm ceilings and qualification, and the
[authoring cookbook](../public/definition-cookbook.md#secret-policy-and-target-format)
for the public-policy workflow. The retired `credential` annotation is rejected.

`FieldDefinition.Name` preserves the exact root data key; `Id` is bounded
metadata. Names fitting the identifier grammar retain their ID unless they start
with reserved `f-`. Other names use `f-` plus full SHA-256 of `"field:"` and the
escaped exact root pointer. Case and Unicode composition are not normalized.
This also hashes literal names beginning `f-`, preventing generated-ID collisions.
Neither human labels nor traversal order determines data identity.

References are closed `{scope: root|item, path: <RFC6901 pointer>}` objects.
Empty pointer selects the context root, `/` the empty-name property; `~0` and
`~1` escape tilde/slash once. Dots and asterisks are literal names. Array indices
are canonical decimal tokens without leading zeroes; `-` is not an existing item.
Item scope is legal only in an admitted repeat context.

Outputs are sanitized basename-keyed objects requiring `format`. Output IDs
default to representable `out-<filename>` or a domain-separated `o-` SHA-256;
explicit bounded IDs are permitted. Expansion uses ordinal output/binding order.
`targetUpdateMode` and `restartRequirement` both default to `unspecified`.
They replace old source `applySemantics`/`restart` vocabulary and grant no apply
or protected-write authority.

Dotenv bindings map literal environment names to scoped non-null scalar
references. JSON/YAML bindings map concrete target pointers to scoped references;
the compiler constructs object members and rejects overlapping target paths.
No dotted-name nesting is inferred. Bindings and projection are mutually
exclusive. Unmapped JSON/YAML copy the effective configuration tree; dotenv and
Markdown require explicit mappings/projections. Projections retain the closed
literal/copy/object/list/repeat/omit/index operations with scoped references.
Generated projection nodes/text are budgeted during expansion before admission.

## Effective values and relationships

Standard `default` is descriptive only. Core resolves eligible `initialValue`
at never-supplied locations, never a separate client seeding policy.
`suggestedValue` changes nothing without deliberate adoption. Explicit omission
suppresses initialization; reset removes override and suppression. Child initial
values do not create absent containers, and required children do not manufacture
an absent optional object. Required means property presence, not nonblank text.
Null is supplied only when nullable; false, zero and empty containers are supplied.

Private snapshots contain exact-name `values` plus distinct concrete `omitted`
pointers under answerContractVersion "0.0.1". Supplied/suppressed conflicts and
overlapping omissions reject atomically. Validation, drafts and composition
consume the same effective configuration.

Applicability is admitted on declared properties, including nested properties
and array rows. Root-scoped references can select declared nested controllers;
item-scoped references select only the current array item. Configuration-root
applicability rejects. Invalid or secret-deferred controllers propagate unknown,
not a guessed branch. Object-local `if` guards admit required presence and
property const/enum tests; `then` and optional `else` contain local required-name
sets. `dependentRequired` is also local, including in nested objects and rows.
These are relationship assertions, not visibility toggles or activation edges;
arbitrary conditional subschemas remain unsupported.

Definition source maps carry bounded public schema pointers, document ordinals
and numeric spans through decoding/lowering. Syntax, duplicate-key, invalid
UTF-8, and unsupported-YAML-grammar rejections capture exact `CompositionSourceLocation`
coordinates (one-based `Line`, one-based Unicode-scalar `Column`, and zero-based
original UTF-8 `ByteOffset` counting any UTF-8 BOM) inside `DefinitionException`
and `DefinitionAuthoringDiagnostic` (`DefinitionAuthoringCodec.TryParseJson/TryParseYaml`
and `DefinitionAuthoringDiagnostic.FromException(exception)`). Raw parser exception messages,
unknown keys, submitted scalars, source snippets, and native paths are stripped
inside Core and never reach diagnostics. Answer correction coordinates are
separate, typed and revision-bound; private map names become entry ordinals.

## Authored presentation and guidance

Presentation uses sections (`id`, `title`, concrete `pointers`, optional
description), journeys (`id`, `title`, ordered section IDs, optional description),
`defaultJourney` and optional `navigation` (`wizard`/`sections`). Section/journey
IDs are bounded lowercase kebab-case, titles 128 and descriptions 2048 characters;
section/journey counts remain bounded at 64/16. Concrete pointers resolve against
the admitted configuration. There are no old group selectors or experience
aliases. Detail is basic/standard/advanced, independent of requiredness.
Absent presentation is neutral, not an answer preset.

Optional `presentation.outputSelector` supplies human task labels for a public,
nonnullable, unconditionally editable root string enum. Its `pointer` identifies
the exact data key; each ordered option has `value`, `title` and nonempty
`artifactIds`. Admission requires exhaustive unique enum coverage, at most 64
options and 64 artifact references per option, and each artifact's root equality
guard must agree with the bound value. The compiler copies this metadata into
runtime admission rather than interpreting it separately. The shared form maps
the literal root name to its editor ID before the ordinary typed edit, including
slash/tilde names. Defaults remain `initialValue`; no display option or resolver
fallback supplies an answer. See the [task-selection example](../public/definition-cookbook.md#output-choices-without-application-specific-ui).

Schema `description` is the ordinary explanation. Extension guidance has optional
instructions (4096), at most four links and sixteen search terms. Instructions
admit multiline plain text and technical punctuation, not template expansion.
Static credential-free HTTPS links may have fragments, not queries. Rendering
and deliberate opening must add no fetching, interpolation or answer transfer.
Useful secret-acquisition help remains an integration-review obligation.

The Event sources keep their target-backed choices and provider predicates in
the admitted definition, not in a client evaluator. The
[versioned contract inventory](../../examples/islamu-event/provider-contract-inventory.md)
records canonical wire values, owner symbols, defaults and evidence limits.
Refresh its independent conformance vectors when the target changes, then revise
both existing families natively and append a Store snapshot. Never infer a closed
enum from a sample default or translate wire values with display labels.
Keycloak connection selection, local deployment and target acceptance are separate
decisions. Conditional requiredness and applicability must be reviewed together:
inactive answers may survive transiently but cannot reappear in artifact output.

Secret descriptors (`x-configurator.secret`) require an effective secret string
context. Kinds are password, opaque-token, symmetric-key, private-key,
password-hash, digest and connection-string; acquisition is local, existing or
issuer. Only local acquisition admits a generation recipe, connection strings never
generate, and a descriptor grants no authentication or target installation.

Localization admits `defaultLocale`, locale-keyed translations, optional
ltr/rtl direction and overrides pointing to existing public text. The compiler
derives sorted runtime locales; runtime checks agreement. Native English/Arabic
and Browser RTL observations are qualified only within the recorded pre-release
scope below. Broader localization policy, translation quality and unexercised
cross-client behavior remain followups.
All admitted metadata participates in canonical identity; YAML comments do not.

## Syntax and identity editing

Both formats use exact bounded decimal canonicalization with no floating-point
rounding. YAML is JSON-shaped strings, numbers, lowercase booleans/null, sequences
and mappings with comments/multiline strings. Quote typed-looking keys. Empty
plain scalars, non-string resolved keys, exact duplicates, merge keys even quoted,
directives, tags, anchors, aliases and multiple documents reject. Case- and
NFC-distinct data names remain distinct; invalid Unicode rejects.

`DefinitionAuthoringIdentityEditor.UpdateRevision/Fork` patches parser scalar
spans and recompiles. JSON offsets are UTF-8 bytes; YAML marks are decoded
character offsets. Other source bytes, comments, quotes, BOM and newlines are
preserved. Fork allocates a new family/revision 1. Native source editing is
public-file custody, not the protected answer writer or filesystem CAS against
an uncooperative external editor.

## Local clients and distribution

Local clients select JSON/YAML explicitly and share source compilation before
answers. Browser remote HTTPS/deep links accept canonical runtime JSON only.
Source/runtime agreement does not qualify every client editing path. Mandatory
capabilities must be checked before answer collection; optional layout degrades
only to a reachable neutral form. No compilation or distribution channel adds
network authentication, target apply or persistent browser answer custody.

## Native maintainer commands

`DefinitionCommands` registers init/check/lint/inspect/describe/diff/test/answer-schema/build/revise
through the existing Spectre registry/preflight and current machine envelope;
top-level `DiscoveryCommands` (`info`) and `SchemaCommands` (`schema list|export`)
replace the removed `definition schema` command. `CliDefinitionHandlers`
owns scaffolding, compilation, paged public field description, semantic revision
comparison (`DefinitionRevisionComparison`), and synthetic fixture execution
(`DefinitionFixtureRunner`). Discovery/read/existence/
staged publication, including schema references, use invocation-scoped
`ICliAuthoringFiles`; `CliIo` requires it explicitly and Program supplies
`PublicDefinitionFiles`. Non-authoring fixtures reject that authority.

Initialization requires project ID/name and exact application version, or an
explicit fork source/destination. Environment scaffolding retains names only,
not example values. YAML is default; JSON has the same source capability.
Discovery admits exactly one configurator.yaml/configurator.yml/configurator.json
at the selected root; explicit source selects one. Check is read-only.

| Route | Local input boundary |
|---|---|
| `CliDefinitionHandlers.ExecuteAsync` (`build`, `check`, `lint`, `inspect`, `describe`, `revise`) | One authoring document or one named project entry. |
| `CliDefinitionHandlers.DiffAsync` and `TestAsync` | Both diff operands and the definition under test can be authoring projects; compiled JSON comparison/test inputs remain supported. Fixtures are separate single documents. |
| `CliDefinitionHandlers.InitializeAsync` (`init`, `--fork-from`, scaffold/import) | Single document only. Forking does not duplicate a project or its fragments. |
| `CliIoOperations.DefinitionAsync` (`definition answer-schema --definition`, `artifact`, `catalogue`, `secret`, `profile` file inputs) | Single-document ingress, not local graph authority; project authoring directives are rejected. Build the project first and pass its compiled JSON here. |
| `VerifyAnchorAsync`, `revise --against`, Browser/registry, and `eng/configurator/DefinitionDelivery.cs` | Anchors and Browser/registry consume runtime definitions, never graph input. DefinitionDelivery stays single-source plus canonical JSON; no project delivery receipt is established by this change. |

`CliDefinitionSource` recognizes source-only root members through the existing
authoring codec. `PublicDefinitionFiles` then delegates project acquisition and
semantic compilation to Artifacts; the unverified probe does not supply the
published bytes. On supported Linux filesystems, the reader captures and
rechecks the declared closure, and build uses the resulting canonical bytes.
Other hosts refuse project operations; ordinary single files remain portable.

Build is create-only at dist/configurator/revisions/&lt;revision&gt;.json by default,
accepts identical existing canonical bytes and rejects conflicts. Default history
anchors bind family/revision/digest even when another destination is selected.
Revise requires a matching prior family/current revision; semantic changes
increment once, overflow rejects, unchanged canonical content leaves source alone.
A changed revision goes to separate create-only `--output` in the same format;
for a project, keep the draft beside the entry to preserve relative include
meaning. Only the entry's revision token changes. The CLI compiles the amended
root with captured fragments and checks the original closure before committing.
Source adoption and later build are separate actions. Check/build support
`--against` and reject an explicitly missing anchor. A supplied prior cannot
replace different recorded history.

Public paths reject ancestor symlinks. Staged writes use same-directory temporary
files and no-overwrite rename; generated output cannot replace source/discovery
candidates. This path boundary is not captured-handle/root authority or CAS.
Machine diagnostics are bounded structural codes, never source scalars or private
paths. Successful check/build reports authoringContractVersion: "0.0.1" and
runtimeSchemaVersion: "0.0.1"; downstream independently verifies the canonical digest.
The command envelope belongs to the CLI owner, separately from the authoring/runtime handshake
and private-answer 0.0.1.

## Public schema import

`DefinitionSchemaImporter` is pure computation over bounded supplied schemas;
`DefinitionSchemaSourceFiles` owns root-confined native reads, rejecting links/
traversal with no network fallback. Bounds remain 4 MiB supplied bytes, 64
documents, 16384 parsed nodes, 8192 expanded nodes, depth 24, reference stack 32.
Expansion charges keys, overhead and metadata before emission.

The importer emits `Configuration` and immutable `Transformations`, replacing
the old difference-string API. Each transformation contains Classification,
Code, Location (a bounded public schema pointer) and DocumentOrdinal. No record
contains raw scalar values or native paths. Recursive constrained/enum/nullable
items, typed maps, branches and bounded local refs reach ordinary Core admission.
General unions/combinators, regex, unsupported assertions and nested resource
scopes reject, including assertions in unused retained definitions.

Selected text survives with line breaks/tabs normalized. Defaults/examples are
discarded and reported; format/readOnly/deprecated retain advisory annotations.
Answer-bearing leaves default sensitive; writeOnly ancestry is secret.
Structural containers and public const declarations receive explicit public
classification conversion records without lowering protected descendants.
Standalone null schemas convert to a nullable scalar with enum `[null]`.

Strict import reports `schema-bounded-semantics-required` for encountered
`schema-numeric-bounded-domain` or `schema-nullable-variant-domain`;
acknowledgment permits those named differences,
never unsupported assertions or privacy loss. Native 0.0.1 no longer substitutes
required-string-whitespace or UTF-16-length semantics. CLI compiles before source
creation; import is not proof of target-validator equivalence.

## Static environment schema scaffolding

Use `definition init --from-env-schema PATH` with explicit project metadata and
`--environment-dialect docker-run|compose`. This is a separate route from
JSON Schema and `.env.example`. The default `fail` policy has no manual
fallback; `--on-unsupported manual-secret` only enables Core-admitted manual
application-secret substitutions and grants no acquisition authority.

Review the initial `--machine` receipt's `envSchemaReport.transformations`
before adopting the editable source. It retains original classes, logical
locations, and numeric origins without source scalars or native paths. The
CLI parses and compiles the prospective source, bounds the complete report
and file before any preparation, and uses the existing create-only publication
path. See the [two-dialect worked example](../public/cli.md#scaffold-a-definition-from-a-static-environment-schema)
for admission, canonical build, and separate answers-to-dotenv preparation.

## Semantic revision comparison and synthetic fixture suites

`DefinitionRevisionComparison.Compare` compares two admitted `Definition`
revisions by exact field names and artifact IDs without reading answers or
guessing renames. It classifies every difference cleanly as `Behavioral`
(`field-added`, `field-removed`, `type-changed`, `sensitivity-changed`,
`requiredness-changed`, `activation-changed`, `constraint-changed`,
`initial-value-changed`, `secret-policy-changed`, `output-added`,
`output-removed`, `output-mapping-changed`, `deployment-changed`,
`capability-changed`) or `DisplayOnly` (`display-text-changed`,
`presentation-changed`, `localization-changed`, `annotations-changed`) using
value-free schema paths and closed qualifiers.

`DefinitionFixtureDocument.ParseJson/ParseYaml` and `DefinitionFixtureRunner.Run`
admit and execute bounded data-only synthetic conformance suites described by
the generated unversioned `schemas/configurator-fixtures.schema.json`
(`fixtureContractVersion: "0.0.1"`). Closed-vocabulary admission rejects unknown
or executable/network fields (`fixture-member`), zero-case suites
(`fixture-empty`), duplicate case IDs (`fixture-duplicate-case`), empty
expectations (`fixture-expectation-empty`), and suites exceeding 64 cases or
4 MiB (`fixture-limit` / `document-limit`). Each `DefinitionFixtureRunReport`
binds its verdict to `(DefinitionDigest, FixtureDigest, EngineVersion, Scope)`,
separates expected per-case refusals (`PassedExpectedRefusal`) from runner
failures (`Failed`), disposes every composed artifact buffer immediately, and
claims no target runtime acceptance.

Keep assertions specific to the case kind. Preparation accepts `ready` and
`artifacts`, while import accepts `importReady` (autofill eligibility) and
`importCompatibility`. Receiving a compatible import report cannot satisfy
`refusal`. Use `importCompatibility: "compatible"` for that assertion.

## Generated schemas and examples

The native `Configurator.DefinitionSchemaGenerator` owns `--write` and `--check`
for authoring, runtime, answers, and fixtures (`schemas/configurator-fixtures.schema.json`)
`0.0.1` schemas, and `--write-examples`,
`--renew-example-families`, `--check-examples` for the maintained example pairs.
Generic unsigned definition delivery receipts (`release.json`) are owned by
`eng/configurator/DefinitionDelivery.cs` (`--source`, `--definition`, `--receipt`,
`--source-url`, `--app-version`, `--entry`, `--locale`, `--write` / `--check`,
`--self-test`), which enforces byte-exact canonical source/runtime agreement,
declared selectors, credential-free public HTTPS URLs (rejecting loopback,
RFC1918, link-local, CGNAT, ULA, queries, and fragments), read-only `--check`,
prior-receipt preservation on rejection, and explicit `trustBoundary: "unsigned-local-verification-only"` /
`signatureStatus: "unsigned"` non-authority markers.
Renewal uses the native identity editor and allocates fresh family/revision 1;
ordinary writing does not authorize rewriting published identity history.
See the [schema catalog](../../schemas/README.md) for exact commands.

The [support index](STATUS.md) links source/runtime freshness and qualified
client observations to their dated records. Canonical agreement is not target
acceptance. Current compiler freshness, CLI behavior, rendered clients and actual
hosts require distinct evidence; documentation edits renew none of them. General
assertions outside bounded-v0.0.1, application-version ranges, target acceptance,
other hosts, assistive technologies, translation quality, stakeholder/usability
and scholarly proof remain unqualified followups. See the
[integration workflow](../public/integrating.md),
[detailed maintainer guide](../public/integrate-your-tool.md),
[qualification map](DEFINITION_PROFILE.md) and [Core contract](CORE_DEFINITION_CONTRACT.md).
