# Core definition contract

> **Audience:** Contributors | Integrators | AI agents
> **Status:** Current bounded-v0.0.1; candidate qualification and target acceptance are separate
> **Owner:** Core
> **Last Verified:** 2026-10-28
> **Source Anchors:** `src/Configurator.Core/Definitions/`, `src/Configurator.Core/Artifacts/`, `src/Configurator.Core/Authoring/`, `src/Configurator.Core/Profiles/`

The [public reference](../public/definition-reference.md) projects current
admission. The [Definition Standard](../public/definition-standard.md) records
the qualified bounded profile; neither follow-up design nor the historical
[standard audit](reports/DEFINITION_STANDARD_AUDIT_2026-10-28.md) widens the
implemented vocabulary.

## Public API

`SecretGenerationAssessment.IsValid` requires a successful schema, category
and entropy check and an absent error code. It is calculated on read so a
record copy that changes a check cannot keep a stale success flag.

`DefinitionCodec.ParseJson/ParseYaml(ReadOnlyMemory<byte>)` admits closed,
bounded runtime definitions or throws `DefinitionException` with a value-free
`Code` and, when available, public `SchemaPath`/numeric `SourceSpan`.
Clients accepting both document types import `Configurator.Core.Definitions.Authoring`
and call `DefinitionSourceCodec.ParseJson` or `ParseYaml`. The selector accepts
one discriminator. The exact authoring `$schema` enters compilation and
`schemaVersion` enters runtime admission. Mixed or unknown contracts fail
without a second parse attempt against another grammar. Runtime-only callers
use `DefinitionCodec`, which rejects authoring documents. Admission snapshots
data and owns canonical bytes. The digest is computed from those bytes.

`DefinitionAuthoringDiagnostic.FromException` maps runtime failures to public
diagnostic fields. Runtime exceptions carry no authoring dependency.
`DefinitionAuthoringSchema` owns the source envelope, bindings and named
predicates. It reuses the bounded node, projection and reference structures
from runtime serialization. `DefinitionSchema.Generate()` emits only the runtime
grammar.

`Definition` binds `FamilyId`, `Revision`, canonical bytes and digest to the project, application versions and entry points. `Definition.Preparation` is the admitted `PreparationDefinition`: configuration, fields, artifacts, output reach, localization, layout, deployment, source locations and derived capability requirements. Pass it to validation and complete/draft preparation. Fields project the immutable configuration tree; there is no second schema authority. A preparation model is not a distributable definition and cannot enter the registry, profile upgrade or Store. Output bytes have their own digest, not a release pin.

The promoted [Core overview](CORE_DEFINITIONS.md) and
[bounded conformance profile](DEFINITION_CONFORMANCE_PROFILE.md) complement this
detailed source contract. Public adopters start with the
[implemented reference](../public/definitions.md) and
[supported-shape cookbook](../public/definition-cookbook.md). Successful
preparation remains distinct from target semantic acceptance and authorization.

`FieldDefinition.Name` preserves the exact root data key. `Id` is bounded
metadata: a representable name retains its ID except reserved prefix `f-`;
all other names use `f-` plus full SHA-256 of `"field:"` and the escaped exact
root pointer. Literal `f-` names also hash. Names are not normalized or
case-folded. Private answer lookup uses Name, never Id. `Default` exposes
descriptive metadata, while `InitialValue` and `SuggestedValue` are distinct.
Typed `Choices`, recursive `Items` and `Properties` derive from the admitted node.

`DefinitionRegistry.Resolve(familyId, appVersion, digest)` uses exact
declared application versions and canonical identity. With explicit version it
selects the highest compatible revision; unknown family, incompatible version
or digest mismatch rejects. Omitting version and digest requires one registered
revision, never guessed newest selection. Conflicting content under an admitted
family/revision rejects even after registry removal. Publisher/family labels
do not authenticate or curate a source. Active sessions remain pinned.

`AnswerSnapshot(inputRevision, values, omitted)` clones an exact-name
configuration tree and snapshots concrete `DefinitionPath` omissions.
`AnswerSnapshotCodec` admits/serializes the private version-1 envelope.
Its bytes are restricted and are not public definition/cache material.

`DefinitionValidator.Validate` returns immutable `DefinitionValidationResult`:
`IsReady`, root `Fields`, value-free `Diagnostics`, and literal child/row `Nodes`.
Fields expose active/required/provided/error facts. Nodes additionally expose
obligation, missing and readiness facts for progress. Diagnostic root `FieldId`
is metadata; relative segments identify declared properties/rows without echoing
answer values. `TryGetEffectiveValue` is an explicit private-value read seam,
not serialized validation telemetry. Presentation owns disclosure, not validity.

`FieldDefinition.Id`, `FieldState.Id` and the members of `DefinitionSection.Fields`
use `DefinitionFieldId`. Derive the ID once from the exact property name.
`DefinitionValidationResult.FindField` checks the typed ID against the current
validation snapshot. A syntactically valid ID can still be absent. Root-wide
diagnostics retain the empty-string sentinel at their text boundary.
JSON reports carry a field ID as a single canonical string. The converter
validates incoming strings with the same parser used for direct lookups.

`DefinitionValidationSession` owns one traversal's effective values, diagnostics,
dependency resolution and composition budget. `DefinitionValidator` retains the
shared value and condition rules; session state is never cached between answers.

The session evaluates admitted object constraints after requirement settlement.
Conditions use the settled active tree and shared predicate budget rather than
the activation graph. False assertions yield a stable rule ID, severity and
revision-bound correction coordinates. Unknown inputs do not become false
assertions. Warnings are retained by validation, preparation and import; only
errors block readiness. Inverse mapping resolves both operands of a binary
predicate from admissible context before assigning input.

`DefinitionSecretOperations.Resolve` consumes fields and node coordinates from
that same validation, including the selected root variant and typed root-map
entry ordinals. Static `Definition.Fields` is not a prerequisite for a root-map
secret target. Read-only ancestors, omissions, local acquisition and generation
requirements still determine eligibility. Presentation adds the workspace's
consent, revision, logical-identity and operation-generation fences before
adopting generated output.

## Admitted profile schema planning

`DefinitionSchemaDiff.Compare` compares actual admitted source and target
definitions, rejects family mismatch and jointly checks revision/digest
conflicts through `DefinitionRegistry`. It emits deterministic structural schema
coordinates and change categories, including required/optional additions,
removal, type, constraints, activation, sensitivity and secret policy. Renames
remain removal/addition. Deltas contain no defaults, examples, answers or
answer-derived map keys. A digest does not substitute for source content.

`ProfileUpgradePlanner.Plan(UnlockedProfile, target)` reads the authenticated
owner within scoped Core processing, calls the existing target validator and
returns only immutable eligibility and schema facts. Changed hidden secret
policies require replacement even when the retained value incidentally meets
the new constraint. Collections, variants and dynamic maps grant no carry
authority from row ordinals. The result always requires validation again at
actual composition; it grants neither readiness nor target acceptance.
Owned payload/encoded-answer copies clear, liveness is checked before result
publication, and transient managed JSON retains the documented erasure limit.

A compare-only baseline requires a matching independently admitted old
definition for structural planning. Without it, structural results are
unavailable; complete public scalar observations can still compare. Whole
public collections can compare with both actual schemas and complete
projections. Omitted dynamic entries cannot establish unchanged values.
Protected equality additionally requires the held matching commitment key and
context. The caller's admission owner must enforce all previously admitted
revision/digest bindings before planning/adoption; the stateless planner cannot
infer history omitted by its caller.

`ProfileCompositionInput` borrows the live private profile, an admitted target,
an ordinary snapshot containing only current public/replacement answers and
immutable retained-path exclusions. Internal `DefinitionEvaluationInput`
bridges the existing validation, deployment scope and artifact composer without
constructing an ordinary `AnswerSnapshot` from retained values. Combined target
validation permits a newly required public answer alongside an unchanged
retained secret; changed secret policy still requires replacement. Collections
and dynamic keys grant no implicit carry authority.

`ProfilePayloadCodec.RetireRetainedFields` consumes its predecessor before
validating the retirement request and clears consumed bytes even on rejection.
The successor preserves source provenance and comparison identity while removing
whole roots and adding root omissions. Existing borrowed scopes lose authority.
This subset cannot be sealed as the unchanged source snapshot; resealing requires
a fresh snapshot identity. Callers dispose prior prepared outputs before retirement.

`ProfileArtifactComposer.Compose` returns metadata and a disposable
`ProfileArtifact`, with no conversion to ordinary preview bytes. Its explicit
native-save and Browser-download callbacks are deliberate disclosure boundaries.
The scope registers outputs and clears them on disposal; already entered sinks
retain the documented physical-write and managed-copy limits. Scoped sealing
preserves mode, profile identity, comparison key, environment and source-locator
provenance, embeds the admitted target definition and requires a fresh
host-issued snapshot identity. It returns only owned ciphertext and safe
recovery facts.

## Definition JSON

The codec decodes and canonicalizes source before `DefinitionAdmission` checks
the complete document contract. `DefinitionNodeReader` recursively admits the
configuration schema with the same depth, reference and composition budgets.
The reader shares one reference set and one budget throughout the traversal.
`DefinitionNodeReference` resolves local references, `DefinitionNodeRules`
validates schema restrictions and `DefinitionNodeMetadata` checks presentation,
initial values and protected descendants. Both source formats go through
these checks.

Runtime is a closed object with `schemaVersion: "0.0.1"`, `profile: bounded-v0.0.1`,
`familyId`, `revision`, `project`, `applicationVersions`, `entryPoints`, `locales`,
`configuration`, `artifacts`, and sorted `requiredCapabilities`. Optional roots
are `presentation`, `localization`, `annotations`, `deployment`. It does not admit `$schema`,
the old flat project metadata or a root `fields` array.

Authoring has `$schema: urn:islamu:configurator:authoring:v0.0.1`, nested identity,
project, configuration and filename-keyed outputs. The compiler supplies publisher
when absent, default entry point, derived locales, artifacts and computed
capabilities, then re-enters runtime admission. Public runtime parsing recomputes
the capability subset and rejects missing, altered or unsorted declarations.
The closed registry is in `DefinitionProfile.Capabilities`; declaring a name
never activates an unsupported feature.

Product and public contract versions remain `0.0.1` during development even when
formats change. The authoring/runtime handshake and private-answer discriminator
are strings with that value; the [CLI contract](CLI_CONTRACT.md) owns the current
machine envelope. Definition revisions and canonical digests still bind content,
and target-application versions retain their own meaning. The fixed development
baseline never permits replacing an admitted family/revision with changed bytes.

### Deployment context and destination admission

Optional `deployment` metadata binds `recipePointer` and `scopePointer` to
ordinary public finite string answers. Their explicit `initialValue` values
must select a compatible pair. Metadata declares 1–64 components, 1–16 recipes
and 1–16 scopes per recipe. Each scope contains nonempty `componentIds` and
`artifactIds`, an optional eligible `primaryArtifactId`, and optional
`prerequisitePointers` bounded to 1,024 across the deployment root. IDs and
references are admitted before collecting answers. Localized public titles
and descriptions use the existing override coordinates.

`PreparationDefinition.Deployment` retains the admitted `RecipePath` and
`ScopePath` as `DefinitionPath` values. Each scope retains its ordered
`PrerequisitePaths`. The wire format still uses JSON Pointers. Ancestry
compares complete, case-sensitive segments, so `/a` is an ancestor of
`/a/b` but not of `/a~1b` or `/ab`. A selected context is
evaluation-local: no accepted answer, readiness or active-location result is
cached on the shared definition. Eligible projection references and explicit
prerequisites seed scope closure; activation controls and relevant presence
relationships extend it. Structural ancestors do not activate every required
sibling. Global input shape, unknown-member, omission and work-limit checks
remain independent of scoped requiredness. The optional deployment `when`
predicate preserves unscoped task behavior when false.
Scope-control observations use the existing initialization, activation and
uncertainty kernel under the same operation budget. A deferred relationship
trigger blocks an unresolved closure. Excluded array rows retain their concrete
indices as null structural slots, without retaining private row values in the
effective tree; accepted answers remain available for switching back.

`DefinitionValidationResult.ConfigurationContext` publishes the current public
recipe/scope and eligible artifacts with readiness facts. Bundle preparation
uses current eligibility; an explicit artifact outside it rejects. Single,
complete and draft composition derive context from the same accepted snapshot,
so export selection cannot narrow validation or expose retained inactive secrets.

Artifact/output usage metadata is closed: optional `title`, `description`,
`consumerIds`, `surface` and `environmentDialect`. Supported surfaces are
`process-environment` and `compose-input`; dotenv dialects are `docker-run`
and `compose`. Non-dotenv dialects and inconsistent surface/dialect pairs
reject. Scope consumers must contain every recipient of each eligible artifact.
Every dotenv artifact referenced by a deployment scope explicitly declares both
surface and dialect. Generic dotenv artifacts outside deployment metadata use
the Docker run dialect when no dialect is declared.
Portable literal filenames and case-insensitive uniqueness protect aggregate
delivery without authorizing a native overwrite or target application.

Admission computes `deployment.scope` and explicitly used dialect capabilities
`environment.docker-run` / `environment.compose`; runtime parsing recomputes
the exact required subset. Schema generation projects the same closed shape.
The [decision record](adr/ADR-deployment-context-and-destinations.md) explains
ownership and the distinction between local invariant evidence and actual
destination/host qualification.

### Recursive configuration grammar

Configuration is a non-null object. Objects declare
`additionalProperties: false` or a recursive typed value schema; arrays declare recursive `items`. Properties use
exact names; required sets refer to distinct locally declared names. Scalars are
string, boolean, integer and number; container types are object and array.
Nullable form contains exactly one base type plus `"null"`.

Enums are distinct homogeneous scalar values compatible with the base type;
nullable types may additionally enumerate null. Optional, partial choice metadata preserves
typed identity. Scalar const is admitted. Bounds include inclusive/exclusive
minimum/maximum, positive exact multipleOf, minLength/maxLength, minItems/maxItems,
uniqueItems and minProperties/maxProperties in their type contexts. String
length counts Unicode scalars. The 26 registered formats are asserted automatically;
unknown format tokens remain runtime annotations so immutable releases stay admissible.
`readOnly`, `deprecated`, `examples` are annotations subject to privacy/budgets;
writeOnly true raises secret sensitivity.

Closed `x-configurator` admits sensitivity, initialValue, suggestedValue, suggestedFrom,
notBlank, startsWith, endsWith, urlOptions, detail, units, guidance, secret, choices, uniqueBy, applicableWhen, requiredWhen, propertyOrder,
order, placeholder, defaultText, deprecationMessage, widget, rows, syntax, booleanLabels,
itemTitlePointer and displayRawKey. `assertFormat` is retired and rejects.
Missing sensitivity is sensitive. `uniqueBy` follows a concrete item-relative
pointer (or up to eight pointers forming a composite key) through required object
properties to a non-null string. Effective
container sensitivity includes inherited floors and protected descendants.

`suggestedFrom` is closed to exactly one of `pointer` and `expression`, optional `when`, and conflicts
with `suggestedValue`. `DefinitionFieldPresentationMetadata.SuggestedSource`
publishes a retained location for pointer links, or a bounded string plan for expressions,
cloned nullable `When` (`JsonElement`) and three-valued
`EvaluateEligibility(DefinitionValidationResult, AnswerSnapshot)`. This evaluates
the condition over supplied retained answers, including inactive branches,
and fills absent object members from current effective initialization.
It preserves unresolved/deferred validation guards and treats omitted
locations as uncertain. The caller checks custody before evaluation.
It does not adopt any answer. Named source predicates
lower at `when`; runtime admission validates only the ordinary AST.

Guard references (including comparisons' second operands), ancestor floors and
intermediate suggestion targets participate in floor resolution before eligibility
testing. The resolved floor feeds the existing field, answer-schema and retirement
policy; it is not answer state and does not change canonical bytes. A derived
projection and a form suggestion use the same string evaluator but different
read authorities: validated effective values versus explicitly retained operands.
Projection never assigns answers. Full inverse import refuses a derived artifact.
The partial dotenv editor keeps safe, unambiguous direct copy siblings, including
explicitly encoded compounds; a derived
member is never editable and its guard is not evaluated to expose its status.
New plans currently bind statically named root leaves only;
derivations nested in repeats refuse rather than infer an item floor. Bounded
expression nodes consume per-operation work and cumulative UTF-8 byte allowance.
`values.expression` marks expression semantics and `projection.derive` marks the
projection operation. Legacy direct-copy draft placeholders are not derived inputs.

Both endpoints resolve through static object properties to scalar leaves.
Root/container, dynamic/map/sequence/variant endpoints and overlapping paths
reject. Endpoints with generation policy reject. Effective sensitivity is the
maximum along each ancestor chain, including `writeOnly`; source must not exceed
destination. Non-generated secret policies require a provable constraint match.
Finite source const/enum domains validate each value with the existing scalar
validator. Other domains require the same scalar kind (or integer to number),
accepted nullability, enclosing length/numeric intervals, enclosing exclusive
bounds and compatible exact multiples. An asserted destination format requires
the same source format; destination `notBlank` requires source `notBlank`.
A source affix must imply each destination affix ordinally; source URL options
must be at least as restrictive as the destination's.
Unproven containment rejects rather than invoking a general schema solver.
All disconnected link components participate in iterative O(V+E) cycle checking.
The existing document/node/text/predicate budgets bound the graph.
`values.suggested-from` is recomputed on direct admission. Diagnostics identify
the destination's structural schema path without carrying answer values.
Public literal metadata cannot launder private initial/suggested/default/example/
const content through ancestor or child labels.

### Display text, ordering and non-value metadata

`DefinitionDisplayText` resolves display text in one order: localized override,
explicit `title`/`label`, then deterministic humanization. Humanization turns
`SCREAMING_SNAKE_CASE`, `snake_case`, `kebab-case`, `camelCase` and `PascalCase`
identifiers into Title Case with a canonical acronym and product dictionary
(`PUBLIC_BASE_URL` becomes `Public Base URL`, `OPENAI_COMPATIBLE` becomes
`OpenAI Compatible`). It strips an `env.` prefix, renders `__` and `.` levels with
` / `, and returns symbolic literals (versions, CIDR ranges, paths, media types and
text containing spaces) unchanged. `FieldDefinition.Name`/`TechnicalName` and
`DefinitionChoice.Value`/`WireToken` always keep the exact wire value;
`displayRawKey: true` keeps the raw key as the display title.

`DefinitionNode.OptionMetadata` lists every enum member as a `DefinitionChoice`
(display label, explicit-label flag, explanation, deprecation and the index of its
`choices` entry for localization). `choices` may annotate any subset of `enum`;
`deprecationMessage` requires `deprecated: true`. `DefinitionNode.OrderedPropertyNames`
applies `propertyOrder` (with one optional `*` placing unlisted members), then
per-member `order` ranks, then ordinal names. Order is data: canonical JSON still
sorts keys, so digests are unaffected. `FieldDefinition.Properties` and
`Definition.Fields` enumerate in this order.

`DefinitionFieldPresentationMetadata` exposes `placeholder`, `defaultText`,
`deprecationMessage` (as `DeprecationGuidance`), `units`, `widget`, `rows`,
`syntax`, `booleanLabels`, `itemTitlePointer` and `displayRawKey`. Text uses the
markup-free text floor. A placeholder is an input exemplar and is admitted only on
public subtrees; `defaultText` explains target behavior on omission and never
becomes a value. Widget options must match the node: `switch` needs a boolean,
`slider` a bounded number, `select`/`radio` an enum, `rows` a multi-line, Markdown
or code widget and `syntax` the code widget. `itemTitlePointer` must reach a public
scalar through declared object properties inside each list item. Because the
title can appear in a collapsed summary, the list and its enclosing context,
the item, every traversed object and the scalar must all be public and
readable. `DefinitionFieldPresentationMetadata.ItemTitlePath` retains that
checked path, including empty segments. Misuse rejects with `widget-invalid`, `item-title-invalid`,
`deprecation-invalid` or `public-value-protected`.

`DefinitionFieldPresentationMetadata.Tags` contains public ordinal slugs.
Runtime admission validates every declaration, including unused `$defs` and
reference-site metadata, before normalizing tag order for canonical identity.
A declaration requires `presentation.tags`; no tag affects answer readiness,
sensitivity, output or Store curation. `DefinitionTagView` selects top-level
containers and closes the schema view over mandatory root fields and admitted
predicate, suggestion and relationship inputs. Local references are already
resolved by admission. The view omits exemplars, value-bearing annotations,
predicate literals and choice values. Where branch identity requires a
discriminator literal, the schema view refuses rather than emit ambiguous
`oneOf` branches. An empty selection carries no obligations. Only the entire
admitted definition remains authoritative.

### Asserted formats

`DefinitionFormatValidator` owns 26 formats: `hostname`, `ipv4`, `ipv6`,
`ip-address`, `cidr`, `uri`, `http-url`, `https-url`, `origin`, `email-address`,
`slug`, `env-key`, `bcp47-language-tag`, `iso3166-alpha2`, `uuid`, `semver`,
`duration` (RFC 3339 Appendix A), `byte-size`, `unix-path`, `relative-path`,
`oci-image`, `sha256-hex`, `cron-5`, `iso-date`, `iso-datetime`, and
`iana-timezone`. Checks use bounded lexical scanners or an ordinal data lookup,
without regular expressions; validation emits value-free
`format-invalid`. Checks are lexical only and grant no reachability, ownership or
target acceptance. The three calendar and zone formats infer `schema.isoDate`,
`schema.isoDateTime`, and `schema.ianaTimezone`, respectively; the earlier
format tokens do not infer a capability. The authoring compiler
rejects unknown format tokens (`format-unsupported`); runtime admission keeps them
as annotations for historical releases. `pattern` stays unsupported.

`iso-date` accepts ASCII `YYYY-MM-DD` for valid proleptic Gregorian dates in
years 0001–9999. `iso-datetime` adds uppercase `T`, `HH:MM:SS`, optional
`.` and 1–9 digits, and mandatory uppercase `Z` or `±HH:MM`. Clock
hours and offset hours are 00–23; minutes and seconds are 00–59. Leap
seconds, lowercase separators, and implicit local time reject. No instant
or time-zone conversion is performed. `iana-timezone` checks exact case
against the 598 Zone and Link identifiers in the pinned
[IANA tzdata 2026f list](../../eng/configurator/dependency-notices/iana-tzdata/NOTICE.md);
it does not read the host time-zone database.

On December 3, 2026, matched SDK 10.0.404 Browser Release AOT publishes
contained 137 Brotli resources each. Their total compressed size increased
from 18,420,755 to 18,425,482 bytes (+4,727) when the three calendar/zone
formats and their capabilities were added. This measures the complete
published asset set, including the independent worker; it is not the size
of the names table alone or a first-load timing measurement.

Shared node admission parses `startsWith` and `endsWith` (1–64 Unicode
scalars; ordinal) and closed `urlOptions` once. The validator intersects them
with the base constraints for answers and admitted value metadata. A local
reference overlay cannot replace an inherited lexical assertion with a
different declaration. The inferred capabilities are `schema.literalAffixes`
and `schema.urlOptions`; direct runtime bytes must declare the exact inferred
set. Affix failures use `value-invalid`; URL failures use `format-invalid`.

URL options apply only to `uri`, `http-url`, and `https-url`. The optional
scheme list is normalized to an ordinal ASCII case-insensitive set of 1–16
distinct names. When options are present, a host is required by default.
`allowNoHost: true` requires `uri` and an explicit scheme list; `http`, `https`,
`ws`, `wss`, and `ftp` remain subject to host/port checks even on `uri`.
Opaque forms are validated as lexical strings, not interpreted. `noTrailingSlash`
uses the original path ending before `?` or `#`, not a decoded or normalized URI.
The separate credential-free public guidance URL policy is unchanged.

### Applicability across nested members

Root-scoped references are tracked by full path. A nested member may depend on a
sibling inside the same root object (`/ai/provider` on `/ai/enabled`); admission
orders siblings by the paths their subtrees read and rejects references to the
node itself, an ancestor or a descendant as `activation-cycle`. The validation
session resolves siblings in that order and evaluates such conditions against the
partially resolved root object. Output and deployment selectors may be nested when
every ancestor is a public, required, unconditional and non-nullable object.

### Optional groups, conditional requirements and undecided values

An object that is not listed in its parent's `required` is an optional group:
its members are collected and their own `required` lists apply only while the
object is present. Presence is the inclusion decision, so a synthetic boolean
toggle is unnecessary. `x-configurator.initialValue` may open a public object
that holds protected members when the value supplies none of them
(`DefinitionNodeMetadata.SuppliesProtected`). An opened object may omit its required
members, which become obligations (`DefinitionValidator.ValueValid(..., requireMembers: false)`).
Explicit omission of the object suppresses the initial value.

`x-configurator.requiredWhen` makes a named object member required while a
predicate holds. It shares `applicableWhen`'s grammar, reference validation,
dependency ordering and `activation-cycle` rules
(`DefinitionValidator.NodeConditions`), is decided only for collected members,
and rejects with `relationship-invalid` when the member is also in `required`
and with `condition-context` on the configuration root, list items, map values
or branches. Nested members join `childRequired` in `ResolveProperty`;
top-level members join relationship settlement beside `if`/`then` and
`dependentRequired`. An undecided `requiredWhen` is reported like an undecided
applicability condition. Use local `if`/`then`/`else` for sibling rules and
`requiredWhen` when the controlling answer lives elsewhere.

Undecided values are tracked by path. A missing nested member, a deferred nested
secret or an undecided nested condition records its location
(`DefinitionValidationResult.UnresolvedLocations`, nested `DeferredLocations`);
only top-level causes record a whole member name. A condition reference is
undecided when it overlaps an undecided location, so a missing member never hides
an answered sibling. Draft composition refuses a copy that reads or contains an
undecided location (`draft-dependency-unresolved`) and evaluates `when` against
`UndecidedRoots` and `UndecidedLocations`; editable and import projections and
deployment scope resolution use the same pair.

### Authoring lowering

`EnvSchemaLowering` reads file defaults through `EnvSchemaPolicy` and
computes protected keys before `EnvSchemaFieldLowering` classifies each
field. Reference checks and binding proofs run before selection and
projection. The passes share the import work budget. A rejected reference
cannot become valid merely because projection would discard its field.

`EnvSchemaPosition` requires line and column. The item, end-column and
document coordinates default to zero. `EnvSchemaScaffoldIdentity` requires
the family, revision, project ID, name and application version. Publisher
remains optional. `DefinitionFixtureCaseResult` snapshots observed diagnostic
codes and artifact IDs. A failure code always takes precedence over an
expected refusal when computing the case outcome.

`DefinitionFixtureDocument.ParseExpectation` restricts `ready` and
`artifacts` to preparation cases and `importReady` and `importCompatibility`
to import cases. The fixture schema mirrors that split. The import runner
checks `AutofillEligible` for `importReady`. A compatible report fails a
refusal assertion even if the asserted string matches its success code.

The authoring compiler lowers conveniences before runtime admission, so runtime
documents contain only canonical keywords:

- `DefinitionSchemaLowering`: `choices` without `enum` synthesize `enum` in
  order; authored mapping order becomes `propertyOrder` (from source positions,
  only when no explicit order exists); generated byte secrets infer
  `minBytes`/`maxBytes` and encoded length, generated passwords a minimum length.
- `DefinitionPredicateLowering`: root `predicates` referenced as
  `{"op":"predicate","name":…}` are inlined; cycles reject `predicate-cycle`,
  unknown names `predicate-unknown`, chains deeper than 16 `predicate-limit`.
- `DefinitionLocalizationLowering`: keys such as
  `…/x-configurator/choices[value=LOCAL]/label` resolve to the choice's index, adding
  a choice entry and humanized English label when needed.
- `DefinitionOutputLowering`: bindings accept a pointer string, `{ "literal": … }`,
  an explicit reference, `{ "derive": expression }`, or a dotenv compound copy;
  `includeBindings` reuses another output's bindings
  (dotenv with dotenv, JSON with YAML); `bindObject` binds each member of an object
  (`only`/`except`, optional JSON `target`); output `when` guards the artifact.

Section `detail` and `applicableWhen`, collapsible `groups` (whose pointers must
lie within the section's pointers), journey `detail`/`applicableWhen` and nested
section pointers are runtime presentation data exposed as `DefinitionSection`,
`DefinitionSectionGroup` and `DefinitionExperience`; they never change validation.

### Declared authoring projects

`DefinitionAuthoringCompiler.Merge` takes a captured plan, the operation's
`CompositionBudget`, and cancellation. The plan contains first-visit source
ordinals and owned bytes; each edge records its declaring ordinal, declaration
slot, target ordinal, selection and source span. It contains no native handle,
physical locator or resolver. Core preflights JSON/YAML with exact decoded
keys once, then merges disjoint declarations in DFS order. Env declarations
are classified in full before selection. The same budget tracks preflight,
merge and shared lowering work across the closure. The assembled document
passes through ordinary definition admission once.

The source map rebases file-local spans to the declaring ordinal. A selector
failure points to the include; a field failure can point into its fragment.
Coordinates are diagnostics, not canonical content. `ReviseRoot` changes the
root revision token in an unpublished draft. It does not edit a fragment or
authorize replacing a file.

### Static environment declarations

`EnvSchemaReader.Import` reads bounded UTF-8 bytes under an explicit destination
dialect and refusal policy. It classifies the whole source before applying
selection, including unused directives and types. Project fragments share
composition work counters; direct import neither acquires a source nor creates
a release identity. The result carries sanitized configuration and binding
intents, with independent document ordinal, item ordinal and 1-based position.

`@defaultSensitive=inferFromPrefix(PUBLIC_)` gives exact matching keys a public
default, not a declassification grant. Nonmatching keys remain protected unless
explicitly public and no higher floor applies. A resolver, internal control,
protected operand or controlling predicate raises the floor before retention.
Reviewed metadata is opt-in. Neither secret nor descriptive defaults become
operator answers.

The static reader lowers typed guards and string derivations to the same Core
predicates and expression wire as native authoring. `@currentEnv=$APP_ENV`
names an input in the file; `forEnv` compares its answer and never reads the
process environment. A derived output does not become an editable answer field.
Compound dotenv bindings use `{from, encoding}` and add `separator` only in
delimiter mode. The same Core codec owns composition and editable inverse
conversion. See the [static profile](env-schema/env-schema-profile-v1.md) and
the [synthetic vectors](../../examples/env-schema-profile/vectors.json).

### Answer schema and quality lint

`DefinitionAnswerSchemaGenerator` turns one admitted definition into a Draft
2020-12 schema for its private answer file: identity pinned through `$id` and
`x-configurator` (`familyId`, `revision`, `definitionDigest`), typed `values` in
authored order, `markdownDescription` hover text (units, omission behavior,
choices table, deprecation) and optional `omitted` (`default: []`). Secret leaves
are `writeOnly` with bounds only, never enum, const, default or examples. It
reads no answers. `DefinitionQualityLinter` reports `raw-identifier-title`,
`verbatim-choice-label`, `jsonpath-description`, `exporter-diagnostic-description`,
`missing-deprecation-message`, `missing-section-description`,
`required-secret-missing-guidance`, `secret-missing-acquisition-guidance`,
`required-setting-missing-guidance`, `choice-missing-guidance`,
`choice-duplicate-explanation`, `description-missing-format-hint`,
`section-high-required-density` and `unreferenced-journey-section` without
changing admission. Static requiredness propagates through required ancestors
only; optional containers and dynamic rows do not imply required leaves. Existing
`guidance.instructions` satisfies required-setting guidance; declared
`secret` acquisition policy or `guidance.instructions` satisfies secret
acquisition guidance on both required and optional secrets; case-insensitive
distinct `explanation` text satisfies choice guidance; concrete examples or format
cues satisfy asserted lexical formats; and `section.Groups` covering required leaves
keep ungrouped required leaf counts at `<= 12`. The schema importer drops
titles that only echo their key.

Each admitted definition lazily builds one immutable `DefinitionOutputReachIndex`.
It indexes emitted data references by literal JSON Pointer segments, not field
IDs. An empty root copy covers the entire tree. A container is reachable when
it or a descendant is copied; a repeat binds its item paths to array rows
without treating unused siblings as data. Projection guards propagate to
descendant operations but do not count as data references and still determine
protection independently. Across all outputs, one unguarded data route takes
precedence over conditional routes; no route is `Never`. Reach assumes a
supplied, applicable field and does not establish output eligibility or success.
The index never reads answers or evaluates predicates.

Quality lint reports `field-not-written` for a required top-level field
with no data route, except fields containing only explicitly declared
deployment controls (recipe, scope, or deployment activation operands).
`weak-secret-boolean` and `weak-secret-length` concern
declared or inherited secret sensitivity and schema constraints: boolean type
or a string `maxLength` of seven or fewer. Actual values and low minimums do
not produce these advisories. Answer admission and validation are unchanged.

Typed map entries use the same resolver and constraints as declared children.
Diagnostics/completion metadata use bounded entry ordinals, not private keys.
Discriminated oneOf admits 2-16 closed object branches with exactly one eligible
common required scalar const property; ambiguous/duplicate selectors reject.
Nullability is handled outside branch selection. Configuration-root maps,
variants and property bounds use the same owner, not client-side special cases.

Local `$defs`/`$ref` resolve from the configuration root under existing node,
depth, scalar and reference-stack budgets. Fragments begin `#/$defs/`; percent
encoding, remote/dynamic/cyclic references reject. Declarations are checked even
when unused; reference expansion cannot hide unsupported assertions or amplify
metadata beyond the work budget. Reference annotation merging preserves the
strongest sensitivity and writeOnly floor. Arbitrary regex and general
combinators remain outside the selected profile.

Asserted formats are hostname, email-address, uri and http-url. They perform
bounded lexical checks only; their exact ASCII domains are in the
[public registry](../public/definitions.md#asserted-formats).
Uniqueness uses canonical bytes and hash buckets with structural confirmation,
clearing temporary canonical byte buffers; hashes are not value-equality proof.

### Paths, conditions and presence relationships

`DefinitionPath` uses RFC6901 concrete pointers, ordinal segments and structural
equality. Segment construction snapshots the caller's collection and checks the
escaped pointer length without serializing it. Equality compares segments and
hashing uses their ordinal content; pointer text is produced only when requested
or retained from parsed input. Empty string selects root; `/` selects an
empty-name property. Escape
tilde/slash with `~0`/`~1`, decoded once. Dots and asterisks are literal. Existing
array indices use canonical nonnegative decimal tokens with no leading zeroes;
`-` is not an item. Invalid escapes and Unicode reject.

Scoped references are exactly `{scope: root|item, path: <pointer>}`. Root selects
the effective configuration; item requires an admitted repeat context. Data
names never become expressions, paths inferred from dots or global searches.

Applicability on declared properties uses root- or row-item-scoped `exists`,
`equals`, `notEquals`, `in`, `all`, `any`, `not`.
Leaf predicates use `reference`, plus typed `value` or nonempty `values`;
compounds use nonempty `operands`, exactly one for not. Root-scoped controllers
may select declared nested locations. Unknown references and activation cycles
reject. Item scope exists only in an admitted array-row context; applicability
on the configuration root rejects. Each row retains its own invalid/deferred
controller set, so one row cannot activate another row's fields.

Missing leaf controllers evaluate false. Present null exists when valid under a
nullable schema. Invalid/secret-deferred controllers propagate unknown; not
preserves unknown, all settles on false, any on true, otherwise unknown remains.
No unresolved secret dependency becomes guessed branch authorization.

Local object `if` guards support required presence and property const/enum
assertions; consequences are `then.required` and optional `else.required`.
`dependentRequired` names locally declared properties. Guards lower into the
same predicate kernel; property assertions without guard requiredness are
vacuously true for absent values. Relationship edges do not order activation,
so mutual requirements are legal. Definite missing work survives an invalid
controller elsewhere in the same container.

Runtime validation diagnostics carry an immutable `DefinitionCorrectionLocation`
bound to the snapshot's `InputRevision`. Segment kinds distinguish declared
`Property` names (including numeric names), `ArrayRow` indices and `MapEntry`
indices. Dynamic keys never enter this model. `RelativePath` projects the existing
safe coordinates; map entries remain `@entry` plus ordinal. This Core coordinate
does not grant stale client callbacks correction authority; client adoption and
generation fencing are verified separately.

`DefinitionSourceMap` is immutable definition-only metadata, separate from
canonical bytes and digest. The existing JSON token reader and YAML events
capture document ordinal 0 and one-based numeric line/column spans (exclusive
end). The bounded projection maps known schema positions and declaration names,
not unknown member names or literal/default/example data trees. Runtime admission
attaches its known enclosing schema position; authoring compilation rebinds that
position to the original source span. Unmapped positions fall back to a known
public ancestor, or a code-only error. No filesystem path or reference value is
published.

## Effective values and known semantic limits

The private envelope contains exactly `answerContractVersion: "0.0.1"`, object `values`
and distinct concrete `omitted` pointers. Snapshots reject supplied/suppressed
conflicts, duplicate and overlapping omissions; definition validation checks
omission paths against declared shapes. Values retain exact root names/nesting.

Core owns effective-value resolution for validation, drafts and output:

| Input state | Resolution |
|---|---|
| Supplied value, including false, zero, empty string/container | Preserve and validate |
| Supplied null | Present only if nullable |
| Explicit omission | Missing; suppress initialValue |
| Never supplied with eligible initialValue | Use admitted initialValue |
| Never supplied otherwise | Missing |
| Reset | Remove override and omission, making initialization eligible |
| suggestedValue | Inert until deliberately adopted |
| Standard default | Descriptive, never inserted |
| Absent container with initialized children | Keep container absent |
| Present container with never-supplied children | Resolve eligible initialization recursively |
| Inapplicable root or nested property | Exclude from effective validation/output |

Required means presence, not whitespace rejection; notBlank/length assertions are
separate. Required descendants do not create absent optional containers. Clients
must not seed required containers or maintain a second effective-value policy.

Admission/editor validation does not prove every runtime output composable, a
target validator equivalent, or every client qualified. Broader/nested conditions,
expanded localization policy retain their separate follow-up status. Source maps
and the current machine diagnostics are implemented; package and target evidence
remain separate.

## Artifact preparation and inverse import

`DefinitionArtifactComposer.Compose(definition, artifactId, answers)` yields
`DefinitionArtifactResult` with success, artifact and diagnostics. Artifact bytes,
digest, definition/input revisions, artifact ID, filename, media type and
sensitivity bind the result to admitted content and one answer snapshot.
`DefinitionArtifactSerializer` writes admitted projected values as YAML, dotenv
or Markdown. Composition retains validation, projection, size checks and owned
buffer clearing; serialization does not grant publication authority.
An explicit dotenv copy `encoding` selects `json` (list or record) or `delimiter`
(a homogeneous, non-nullable scalar list with one literal separator of 1–16
UTF-8 bytes). Unannotated copies remain scalar-only for dotenv. The codec
rejects ambiguous empty segments, separator collisions, decoded controls and
duplicate decoded JSON keys before materializing JSON values. Per-value and
destination byte ceilings plus shared parsing/normalization budgets apply.
An encoded editable value is exposed only when its whole schema subtree,
ancestors and relevant guards are public. Plain output remains restricted.
All answer-derived artifacts are restricted. Managed `Format`, `ApplySemantics`
and `Restart` use `DefinitionArtifactFormat`, `DefinitionTargetUpdateMode` and
`DefinitionRestartRequirement`. `DefinitionArtifactVocabulary` maps their exact
wire tokens, including `generationOnly`, and rejects undefined enum values on
output. Admission remains case-sensitive and rejects numeric, null and missing
runtime tokens. Internal enum numbering never enters canonical definition bytes.

Source targetUpdateMode is unspecified/create/merge/replace/import/reconcile/
generationOnly; restartRequirement is unspecified/none/process/deployment.
Both default to unspecified. A recommendation never grants apply, administration,
native I/O or target acceptance. Filename hints do not select authorized paths.

JSON/YAML bindings use concrete target pointers; dotenv bindings use literal
environment names. Source values are scoped references. Overlapping target paths
reject. The compiler expands bindings into object/copy projections; absent
JSON/YAML mappings copy the effective root. Dotenv/Markdown require mappings or
an explicit projection.

Projection operations are literal, copy, omit, index, object, list and repeat,
with root/item references and bounded expansion. Item references require repeat;
index emits the current index. Optional `when` uses the sole admitted predicate
kernel with the current root/item schema context.
Missing/inapplicable copies omit rather than invent null. Dotenv requires
non-null scalar members; Markdown requires string lists and escapes substituted
formatting/link-sensitive text. Admission checks Markdown list/copy/repeat/literal
result shapes and rejects nullable repeat sources before answer collection.
An explicit omit does not acquire a null result type.
Output remains data, not executable templates.

Dotenv destinations declare `environmentDialect`: `docker-run` uses literal
`KEY=value` assignments; `compose` uses double-quoted literals with escaped
backslashes/quotes and doubled dollars. A supplied empty value remains an
assignment and never requests inheritance from the host environment. Destination
keys use ASCII letters, digits and underscores, beginning with a letter or
underscore; case-insensitive duplicates reject. Values containing controls,
newlines, invalid Unicode or values exceeding the existing byte bounds reject
without partial output. Encoded line/file limits include escaping overhead.
`DotenvCodec` accepts the explicit `EnvironmentDestinationDialect` independently
of `DotenvPurpose`: existing template-placeholder restrictions remain separate
from actual destination values. Destination parsing never evaluates shell text;
Compose interpolation that cannot be resolved literally is refused.

Docker and Compose consumers were qualified using synthetic files with an
allowlisted environment, including a negative Compose host-variable precedence
case. Direct Docker used an installed image, an explicit reachable endpoint,
disabled networking and `--pull=never`; a codec round-trip alone does not
establish consumer qualification. See
[Docker environment files](https://docs.docker.com/reference/cli/docker/container/run/#env)
and [Compose interpolation](https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/).

`DefinitionDraftArtifactComposer.Compose/ComposeBundle` returns disposable draft
artifacts, completions and value-free diagnostics. Only genuinely missing active
secret leaves defer; malformed supplied values and ordinary missing values block.
Inactive provider secrets are absent from both complete and draft output, including
placeholder fields and completion obligations. The composer uses the validator's
deferred locations rather than reconstructing applicability while copying objects
or repeated rows. Accepted inactive answers may remain in the transient workspace
for switch-back; revocation clears secret leaves regardless of applicability.
Unresolved secret-dependent outputs are withheld by artifact ID. Completion
locations identify remaining work, not proof of complete readiness. Draft dotenv
uses blank assignments and a warning; JSON/YAML placeholders remain draft-only.
Fatal bundle failure clears owned outputs; disposal invalidates reads/clears bytes.

`DefinitionValidator.ValidateDraft` is the shared draft seam.
Its internal concrete deferred-location set contains paths only, not a second
answer tree. The predicate kernel intersects an item reference with those
locations to preserve unknown for a missing secret. A different nonsecret field
in that row stays independently readable; the composer does not implement a
second missing-controller interpreter.
`DefinitionBundleComposer.ComposeActive` selects active complete outputs from one
snapshot, skips intentional artifact omission and rejects an empty active set.
Explicit single-artifact composition remains strict about omitted selection.
Bundle composition owns one internal `ValidatedComposition`; it validates once
and composes each emitted artifact once. Callers cannot supply trusted validation.
`DefinitionPreparationSession` (`PrepareAsync`, `PrepareActiveAsync`,
`PrepareActiveDraftAsync`) exposes the same Core-owned single-pass validation and
streaming canonical `Utf8JsonWriter` projection directly into `ZeroingByteBufferWriter`
(eliminating intermediate `JsonNode` reparsing and per-scalar `UTF8Encoding`
allocations) with an optional caller-owned cooperative yield callback every 256
validation or projection nodes and at stage/artifact boundaries. Read-only
unmodified subtrees validate directly over `JsonElement`, and `DefinitionNode`
precomputes `RequiredSet` and `HasOptionalDescendant` at admission time.
Fatal/aggregate-budget failures and mid-yield cancellations zero owned staging
buffers and dispose staged output before returning or throwing. Cancellation is
observed at validation/projection boundaries and before output transfer.

The local `Configurator.Core.Preparation` diagnostic listener exposes public
artifact IDs and a draft-mode Boolean, never answers or retained measurements.
See [single-pass ownership](adr/ADR-single-pass-preparation-ownership.md).

`DefinitionImport.GetCapability` describes bounded inspection and strict-autofill
support separately. The inverse admits exact direct copies, objects, structural
literals, fixed lists with stable positions, complete one-to-one repeats and
ordinal checks in supported JSON/YAML/dotenv projections. One unambiguous,
schema-valid public scalar equality selector may establish artifact context;
it is not a file-observed answer. Filtered rows, overlapping source assignments,
guessed hidden values and unsupported conditions refuse. Numeric declared names
remain properties; arbitrary source array-index mappings are not inferred.

`DefinitionImport.Inspect` owns one recovered-evidence snapshot and returns a
disposable assessment with a detached immutable value-free report. It checks
structural metadata and accounts for unknown input without printing private
names or values. The sole validator's supplied-evidence mode disables
initialization and distinguishes observed value, proved absence, unobserved and
context-derived value. A whole copy proves its subtree; projected children do
not prove an entire object's completeness or cardinality.

Import schema locations, provided-field lists and replaceable-default sets carry
the admitted field IDs. `DefinitionImport.Conflict` takes an exact answer path
and resolves each declared property by name. A generated ID alone cannot
identify a property in that path. The returned schema location stops before
dynamic entries, and the diagnostic carries no private path or answer value.

`InspectAsync` and `AssessAutofillAsync` accept a caller-owned cooperative yield
callback. Charged traversal yields every 1,024 work units without changing
semantic counters or limits. Validation additionally yields every 256 validated
nodes because path, dependency and constraint resolution makes those visits
more expensive; these checkpoints do not charge extra work.
Input and answer-snapshot canonicalization use the
same synchronous/asynchronous canonicalizer, with separate scheduling
checkpoints every 1,024 normalized nodes; these do not charge additional semantic
work. Validator container materialization likewise yields every 1,024 JSON nodes
without changing semantic charges. It writes private UTF-8 directly, clears its
owned byte buffer on every exit, and reuses the resulting immutable element only
within the current node's checks instead of serializing that node repeatedly.
Scalar materialization retains its bounded synchronous path.
`AnswerSnapshot.CreateAsync` shares admission and immutable ownership
with its public constructor. Whole root-member copies enter that snapshot
directly instead of being serialized through an intermediate JSON tree.
After recovery completes, its private observation dictionary transfers directly
to the immutable evidence owner. No caller retains mutation authority and no
second full dictionary is constructed at the publication boundary.
Cancellation is checked after suspension; Browser answers are not transferred
to a Web Worker.
The synchronous APIs require their shared no-yield operations to be completed
before reading their results.

Unknown/invalid controllers, including objects with invalid variant selectors,
remain unknown to dependent rules. Proven absence
retains existing missing-reference and property-assertion semantics.
Missing required is reported only where applicable absence is proved;
unrepresented obligations remain unassessed. Initialization cannot hide absent
file members. Normal `Validate` and `ValidateDraft` retain workspace semantics.

Partial root copies cannot establish whole-root property-count coverage.
Unproved minimum/maximum coverage remains unassessed, while a represented-member
lower bound that already exceeds a maximum is a known blocker. Proved
missing-required facts are emitted before subsequent traversal can hit a limit.

The report separates completion, compatibility, coverage, inventory and file-level
autofill eligibility. Bounded work or retention stops preserve known blockers
and report incomplete coverage/inventory with a retained lower bound, not an
invented exact total. Safe diagnostic facts are emitted during the same
validation traversal, so a later limit cannot discard earlier findings. Paging
does not repeat validation or change assessment completeness.

`DefinitionImport.Assess` remains strict atomic prefill over these same
primitives; the owned assessment's `AssessAutofill` rechecks a current snapshot.
Unknown content, structural mismatch, invalid supplied values, inactive mappings
and nonreplaceable conflicts cannot partially apply. Provenance-owned replaceable
defaults do not grant permission to overwrite explicit answers or omissions.
Imported members must survive the existing validator's effective-tree projection;
the importer does not implement another conditional evaluator. Strict rejection
returns no candidate. Successful prefill remains private answer data, not a
readiness or target-acceptance claim.

Strict failure retains only the public root diagnostic and a separate `Schema`
address. That address preserves admitted literal property names and stops before
rows or dynamic entries. It never contains a candidate's future
`DefinitionCorrectionLocation`; successful adoption must be followed by ordinary
current-workspace validation for correction authority.

File coordinates, declared schema locations and current-workspace correction
tokens are distinct authorities. Inspection never mints workspace corrections
from imported row/map ordinals. All raw import is potentially secret-bearing;
interactive acquisition/custody and deliberate adoption remain with Presentation
and its thin adapters. See [assessment boundaries](IMPORT_COMPARISON.md) and
[the operator workflow](../public/import-and-compare.md). Actual client and
resource qualification is recorded separately from this semantic contract.

### Captured editable Environment projection

`DefinitionImport.CaptureEditableScope(definition, artifactId, answers)` returns a
value-free `DefinitionEditableProjection`, separate from whole-file
`GetCapability`, `CanImport`, `Inspect` and strict prefill. It requires a selected
dotenv artifact with an object projection; otherwise it has no editable mappings.
`IsSupported` means only that at least one captured mapping is editable, not that
the artifact has a complete inverse.

Capture uses `DefinitionValidator.ValidateDraft` for effective values, inherited
activity and unresolved/deferred/error facts. Eligible members are valid dotenv
keys with direct root-scoped copies to non-root, non-nullable scalar paths through
declared object properties, without variant traversal. The source path and all
ancestors must be public. Dynamic entries, array indices and compound values are
not editable. Artifact/member conditions must resolve active, and the validator's
source node must be active.

`Coverage` contains definition keys, optional exact `DefinitionPath` pointers and
`DefinitionEditableCoverageKind`, not answers: `Editable`, `ReadOnly`, `Protected`,
`Inactive`, `ConditionUnresolved`, `Unsupported`, `Ambiguous` or `Controller`.
Literals/omit start read-only; repeated source paths and case-insensitive key
collisions exclude ambiguous assignments. Controller references are collected from
projection conditions and applicable source/ancestor conditions, recursively
including controllers' own applicability. A mapping equal to, above or below a
controller path is excluded. Coverage classification also accounts for activity
and ambiguity; it is not a second schema or disclosure authority.

The capture binds family, definition revision/digest, artifact ID and input
revision. `IsCurrent` checks definition identity and input revision and compares
recomputed coverage for the captured artifact. The workspace owner must separately
fence lifetime and consent; the method neither mutates nor rebases answers.
`TryConvertValue` accepts only captured editable keys, reuses
`DefinitionImport.TryDotenvValue`, then checks `DefinitionValidator.ValueValid`.
Strings retain explicit emptiness when allowed; booleans require `true`/`false`;
integer/decimal text must match the inverse primitive's exact serialized spelling.
Null and composite conversion are not inferred.

Dotenv codecs and contracts belong to `Configurator.Core.Dotenv`; the separate
`Configurator.Core.Environment` namespace owns the environment catalogue and its
diagnostics. The shared codec's explicit `DotenvPurpose.EditableValues` preserves empty strings
and normalizes one leading BOM and CRLF; default `TemplatePlaceholders` behavior
and ordinary import remain strict. The
[codec and import boundary](IMPORT_COMPARISON.md#editable-value-dotenv-codec)
owns exact limits and coordinate semantics. These Core seams do not establish
Browser Developer editing or atomic Apply delivery.

## Presentation, guidance and credentials

`PreparationDefinition.Presentation` snapshots admitted sections and journeys.
Sections and groups expose ordered `Paths` as read-only collections of
`DefinitionPath`. Wire uses `defaultJourney`, sections, journeys and
optional wizard/sections navigation. Section/journey IDs are bounded lowercase
kebab-case; titles 128, descriptions 2048; counts 64/16. No field-group selectors,
old experience aliases or presets are inferred. Detail maps basic/standard/
advanced to presentation disclosure without changing requiredness.

Optional `presentation.outputSelector` binds one concrete root-relative `pointer` to
ordered `options`, each with an exact string enum `value`, public `title` (128)
and nonempty distinct `artifactIds` (64 references per option). Admission limits
options to 64 and requires exhaustive unique enum coverage. The selected text
field, its ancestors and the root must be public and editable. Every intermediate
property must be a required object. Nullable or conditional properties along
the path, array traversal and non-enum bindings reject. Each referenced artifact must
exist with a root `when` that equals that option's value at the bound root
pointer. This is descriptive metadata for the existing typed answer edit, not
another activation evaluator. Initialization still belongs to Core; explicit
answers and omissions retain precedence. `DefinitionOutputSelector` snapshots
the path and read-only option/artifact collections.

`DefinitionOutputOption.Description` is optional public text (2048).
`NextActions` snapshots authored order as a read-only collection of
`DefinitionOutputNextAction`: `TargetOption`, `Title`, optional `Description`,
`Priority` (recommended/available/optional, default available), and optional
cloned `ProposedWhen` runtime AST. `EvaluateProposal(validation)` uses Core's
three-valued predicate evaluation without changing answers.
Admission permits at most 63 actions per option (4032 overall), rejects unknown,
self and repeated targets, and accepts navigation cycles without traversal.
Action titles/descriptions use the existing 128/2048 text budgets. Conditions
reuse root predicate admission and budgets; authoring lowers named and inline
predicates at these positions. Only nonempty action lists add
`presentation.next-actions`, recomputed exactly by direct runtime admission.
Localization uses actual numeric option/action coordinates, including
`/presentation/outputSelector/options/0/nextActions/0/title`; value-keyed option
coordinates are unsupported. This grammar supplies neither export history nor
automatic navigation or copying; client workflow remains planned.

Guidance has optional instructions (4096), four links, sixteen distinct search
terms (64 each). Multiline instructions permit technical plain text, not template
expansion. Links have bounded titles/URLs, static public credential-free HTTPS,
no query and optional fragment. Consumers render inert text and open deliberately
without automatic fetching, interpolation, opener/referrer or answer transfer.
YAML comments never become runtime help.

`DefinitionSecretSpecification` describes the admitted secret kind/acquisition,
constraints and optional generation recipe for a string. Kinds are password,
opaque-token, symmetric-key, private-key, password-hash, digest and connection-string.
Acquisition is local/existing/issuer. Only local acquisition admits generation;
connection strings never generate. The typed policy establishes the secret floor
through `DefinitionSensitivityPolicy`; reference merges reject downgrade attempts
and conflicting policies. Old credential syntax rejects. An unavailable profile
blocks readiness with `secret-profile-unavailable` rather than accepting unchecked
values. Admission and local policy checks grant no issuer or target authority.

Localization base admits defaultLocale, translations, ltr/rtl direction and
overrides pointing to existing public string metadata ending in title, description,
instructions, label, explanation or units. Runtime locales must match the derived
sorted set. Broader localization policy and actual client rendering remain separate
later qualification. Metadata participates in canonical digest; locale switches
must not alter typed answers or numeric output.

## Canonicalization and bounds

`DefinitionProfile` is the exact-key syntax boundary; `DefinitionJson` remains the
canonical byte/decimal authority. Ordinal object ordering, preserved arrays,
compact UTF-8 without BOM and normalized exact decimals bind identity. Negative
zero is zero. This custom bounded-v0.0.1 profile is not an RFC8785/JCS claim.
Integers are Int64; decimals admit at most 28 significant digits after redundant
zero removal, scale at most 28 and explicit exponents -28 through 28. No rounding,
overflow or underflow fallback admits an out-of-domain value.

Names preserve Unicode scalar values, case and normalization form. Invalid UTF-8,
unpaired surrogates and exact duplicates reject. Case/NFC-distinct keys do not
collide in definition/answer exact mode. Generic composition retains its own key
policy; this profile does not silently change unrelated composition contracts.

Limits remain 4 MiB aggregate source, depth 32, 4096 entries per container,
65536 nodes, 65536 scalar characters and 1 MiB aggregate scalar characters.
Roots cap at 1024, artifacts at 64 and repeated entries at 4096. Stricter importer/
output budgets remain authoritative. Expansion charges work before materialization.
Synchronous and cooperative JSON canonicalization use the same traversal.
The cooperative adapter checks cancellation and yields after charging each
1,024th node, before writing that node. The synchronous adapter writes
directly without waiting on the cooperative task.

YAML admits one bounded JSON-shaped document with lowercase booleans/null,
exact numbers, quoted/literal/folded strings and comments. Empty plain scalars,
non-string resolved keys, exact duplicates, merge keys even quoted, anchors,
aliases, tags and directives reject. Quote typed-looking keys. Distinct case/
Unicode-composition keys remain distinct.

## Examples and qualification evidence

Native `Configurator.DefinitionSchemaGenerator` owns --write/--check schemas and
--write-examples/--renew-example-families/--check-examples. Maintained source/runtime
pairs are minimal-self-hosted, grafana-13.2.2, islamu-event and secret-generation.
`DefinitionSecretSchema` assembles the closed secret recipe alternatives inside
the shared schema; the native generator remains the only generated-file owner.
Fresh definition families/revision 1 are recorded from source in the
[integration guide](../public/integrate-your-tool.md#complete-minimal-configuratoryaml-example).
Changing the development contract requires regenerated current runtimes and a fresh
source/runtime agreement check. Historical results do not qualify changed payloads;
target acceptance, package/host closure and complete interactive qualification
are separate evidence boundaries.

Synthetic answer/output fixtures are not production answers and are never Browser
assets. Grafana format projections do not establish startup, provisioning or
connectivity. Event target semantics remain Event's authority.

## Event coverage handoff

The current Event example and separate Store family declare Standalone/all,
separate-image scopes and Compose component scopes through the same admitted
deployment metadata. Only full Compose includes the separate migration
recipient. Explicit per-role predicates keep API setup, migration and other
partition credentials inactive under Blazor-only scope, even when retained
hosting controls would otherwise require API setup. Process projections map
role Infisical identities into `SecretProvider__Infisical__*`; Compose preserves
its orchestration namespaces. Canonical `ERASURE_*` answers replace duplicate
`PRIVACY_ERASURE_AUTHORITY_*` answer aliases. Event projects the canonical
erasure group into its own internal sections, so each setting is emitted once.
Combined admin origin instead has two distinct consumers: API origin reporting
and BFF host classification. Its two scalar target keys share one answer;
inverse adoption requires matching presence and equal typed values. The
[maintained inventory](../../examples/islamu-event/provider-contract-inventory.md)
records committed defaults, source-only evidence and explicit unsupported
target fields. Synthetic partition material is not target publication authority.

Historical source/test evidence remains under
`tests/Configurator.Core.Tests/EventHandoff/Source` and `EventHandoff/Tests` as
`.cs.txt`, not compiled compatibility shims or passing Configurator tests.
The extraction origin is `configurator-extraction-r2`; the v2 base does not
erase outstanding target-owned obligations.

| Original owner | Event obligation | Configurator boundary |
|---|---|---|
| Platform environment catalogue/invariants | Export Event metadata, activation and documentation vectors | Generic catalogue and neutral invariants |
| Identity correlation environment | Indexed issuer keys, normalization and duplicate rejection | Generic arrays, repeat/index; no issuer special cases |
| Reserved fingerprints | Event privacy-erasure classifications/startup | Restricted outputs independent of field labels |
| Optional email setup | Event dispatch/local-capture topology | No deployment orchestration |
| Offline portability contracts/workflow | Event manifest/package semantics, legal/state vectors | Bounded validation/projection/workflow, not host acceptance |
| Operator identity manifest | Event identity validation/revision/digest | Generic family/revision/digest and data projections |
| Offline legal draft | Scope, provenance and approved-template policy | Declared string/list data, no compliance authority |
| Mixed dotenv contracts | Event provider/bootstrap/identity/email requirements | Neutral parser/codec round trips, bounds and ambiguity |
| Composition scale evidence | Event host/Wire acceptance measurements | Host-supplied evidence, never transferred certification |
| Core architecture Wire vocabulary | Event SetupLive availability | No Event/Explore assembly dependency |

`DotenvEntry`, `DotenvDocument`, `DotenvCodec`, `ArtifactDigest` and setup artifact
policy retain their independent writer role. Event manifest/tenant/legal DTO and
platform catalogue ownership does not move into Core. `CompositionCompiler`
is a bounded offline normalizer, not an Event DTO builder.
Its ordered `IEnumerable<CompositionSource>` overload accepts existing immutable
JSON/YAML sources without paths. Input bytes, normalized nodes, scalar totals,
YAML parser events and merged mapping cardinality are aggregate ceilings;
serialized JSON must also fit the 4 MiB source/output ceiling. Each successful
YAML parser advance charges stream/document markers, keys and container endings
to the same compilation budget. JSON fragments do not reset that budget or
consume YAML events. Separate compilations, definition admission and imports
retain independent budgets. Directory traversal, source rechecks and the native
barrier belong to Artifacts, as described in the
[native acquisition decision](adr/ADR-native-directory-acquisition.md).
`SecretGenerator` consumes the admitted `DefinitionSecretSpecification`, not
Event keys or environment-specific credential hints. Shared validation,
generation eligibility, entropy floors and result disposal belong to the
[cryptography contract](SECRET_CRYPTOGRAPHY.md). Host-supplied scale-profile
evidence cannot transfer Event benchmark hashes or target-acceptance claims.
Generation requires an explicit caller action; admission and validation never
generate a value. `SecretGenerationBounds.From` exposes schema-derived bounds
(`MinLength`..`MaxLength`, `MinBytes`..`MaxBytes`, `ExactByteCount`, required
character classes, and the `128`-bit free-draw entropy floor) and `Evaluate`
validates `SecretGenerationOptions` before generation or preview. `SecretGenerator.Generate`
supports optional tightened `SecretGenerationOptions` and an injected `RandomNumberGenerator`
for uniform 32-bit rejection sampling and zeroes temporary byte/char working
buffers via `CryptographicOperations.ZeroMemory`. A 32-byte opaque token encodes to 43 unpadded Base64url
characters: decoded byte policy and ordinary string length constraints both
apply, in different units.

Secret kind, acquisition, algorithm, encoding, character set, curve and input
source are closed typed contracts. `DefinitionSecretVocabulary` maps their exact
wire spellings explicitly, including `password-hash`, `RS256`, `P-256` and
`pkcs8-pem`; CLR casing and numeric enum values do not define the format.
Undefined enum values reject at cryptographic entry points. Canonical definition
bytes remain owned by admission, so this internal typing does not alter digests.

`DefinitionSecretOperations` owns pure admitted-schema traversal and immutable
answer replacement for CLI and Presentation. It resolves ordinal data paths to
typed validation locations, rejects read-only or explicitly omitted ancestors,
and requires an active locally generatable leaf. Replacement preserves unrelated
answers and omissions. Presentation still owns consent, stable editor identity,
operation generations and the final guarded mutation; Core grants no workspace
or publication authority.

`DefinitionRevisionComparison` and `DefinitionFixtureRunner` remain pure Core
authoring verification primitives with zero ambient file I/O, process launch, or
network access. `DefinitionRevisionComparison.Compare` partitions exact-identity
differences between two admitted definitions into `Behavioral` and `DisplayOnly`
categories without inferring renames or accessing private answers.
`DefinitionFixtureDocument` and `DefinitionFixtureRunner` enforce closed
data-only vocabulary (at most 64 cases, non-empty suites, rejecting unknown or
executable fields fail-closed with `fixture-member`), execute standard offline
preparation/draft/import paths while disposing all composed artifacts, and bind
results to `(DefinitionDigest, FixtureDigest, EngineVersion, Scope)` without
claiming target runtime acceptance. `DefinitionFixtureSchema` owns generation of
the unversioned `schemas/configurator-fixtures.schema.json` contract.

Archived `SetupCompositionInvariantTests` inventory checks are not parser-attack
proof. Production boundary tests and actual target acceptance must be recorded
separately in the owning execution records linked from [STATUS](STATUS.md).
