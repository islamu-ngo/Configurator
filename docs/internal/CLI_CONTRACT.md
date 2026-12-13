# CLI contract

> **Audience:** Contributors | Maintainers
> **Status:** Machine 0.0.1 implemented; package qualification pending
> **Owner:** CLI
> **Last Verified:** 2026-12-13
> **Source Anchors:** `src/Configurator.Cli/Hosting/CliApplication.cs`, `src/Configurator.Cli/Parsing/Registration/CliCommandRegistry.cs`, `src/Configurator.Cli/Execution/Handlers/Discovery/CliDiscoveryHandlers.cs`, `src/Configurator.Cli/Rendering/Machine/CliMachineOutput.cs`, `schemas/configurator-cli.schema.json`

The CLI references Configurator.Core and Configurator.Artifacts plus the admitted Spectre packages.
Local `env-spec` uses a fixed direct-metadata profile, an explicit dialect and separate
private answers. Each invocation calls `EnvSchemaLocalPreparation.Admit` with its supported capabilities.
Check and answer-schema need only the admitted public source. Artifact operations use
`DefinitionAnswerAdmission.AcceptsLocal` and prepare the selected IDs once through
`DefinitionPreparationSession`. The caller owns the prepared bytes until the last
awaited write completes. For a requested draft, `DefinitionValidator.Validate`
measures strict coverage independently of the actual deferral reported by
`DefinitionPreparationResult.IsDraft`. The `localOrigin` object contains
counted transformation classes/codes, uninitialized manual count and output IDs;
it contains neither input bytes, filesystem paths, release fields nor a digest.
Use ordinary protected create-only publication; `localOrigin.draftRequested` is independent
of each artifact's actual completeness. The public [command usage](../public/cli.md) documents all
options, input semantics, confidentiality and exits.
The [generated command reference](../public/cli-command-reference.md) projects
public metadata from the generated 0.0.1 schema; it is not another parser or
semantic specification. Regenerate the schema before the reference and check
both using the [native reference commands](../../eng/knowledge/README.md#generated-command-reference).

## Execution

`CliArgumentPreflight` bounds arguments and identifies the registered route for
help and failures. Each root or branch declaration in `Parsing/Registration`
connects its typed Spectre settings to one executor. The same declarations supply
help and command schema metadata. `CliCommandRuntime` validates the settings,
checks whether the selected operation supports paging and binds the receipt
before the executor can read operational inputs. Handlers receive typed requests
and invocation-scoped capabilities. They return results to the host for settlement
and delivery.

`CliReceiptContext` snapshots the public family and operation, dry-run flag,
selected artifact IDs and bounded detail continuation. It carries no paths,
answers or publication capability. `CliOutcomeLedger` uses that context with the
output byte limit for capacity checks. The host reuses it with the same encoder
after reconciling physical outcomes. A malformed selector maps to safe route
metadata without copying the unknown token.

### Independent executable route assurance

`CliExecutableRouteTests` specifies all canonical executable routes with literal
arguments and expected artifact kind, sensitivity, path intent, write status and
count (with dedicated command tests covering `info`, `schema list|export`, `definition describe`,
`doctor --require`, and `--version`). It invokes `CliApplication.RunAsync` through the real typed parser and
capability dispatch. Registry enumeration detects missing cases only; it never
supplies expected behavior. Removed legacy routes (`env`, `catalogue show`,
`artifact open|format|export|preview`, `definition schema`) are absent from the
closed registry and fail with `CliExitCode.Usage` (`64`) with zero alias fallback. Each required option is omitted independently,
including all repeated artifact selections together. Unknown options, duplicate
mode flags, conflicting modes and malformed definition/source documents must
produce a bounded value-free failure envelope without additional publication.
Read operations preserve inputs; write operations create the specified outputs.
Authoring tests use disposable native directories and `PublicDefinitionFiles`.

`CliProgramTests` owns executable transport checks, including malformed routes,
restricted stdout, signal cancellation and broken delivery.
`CliMachineBoundaryTests` retains physical installed and unknown publication
receipts through later faults, cancellation and receipt failure. Passing
characterization is assurance, not evidence of a repaired defect.

Run the CLI Release build and affected classes using `PROJECTS.md`. The
[standalone package validator](PACKAGING.md#actual-cli-package-contract-validation)
executes a current native package separately; a framework-dependent test apphost
does not qualify that package. With unchanged public metadata, no command schema
or generated reference regeneration is needed. CLI still consumes Core and
Artifacts directly without a Presentation dependency.

### Encrypted local profiles

`ProfileCommands` registers the closed `profile save|list|inspect|unlock|diff|upgrade-plan|adopt|slots|recovery-check`
family. Typed settings validate policy identifiers, explicit destinations and
credential-channel conflicts before I/O, then bind the selected operation's
request. Registered executors invoke `CliProfileHandlers` or `CliProfilePersistence`. `CliProfileInput`
reads bounded inputs, `CliProfilePersistence` owns save and publication, and
`CliProfileResults` projects receipts. Internal store and keyring factories
let focused tests replace native boundaries without
changing the executable's default `LocalProfileVaultStore` and
`OsKeyringProvider` ownership.

The only admitted policy is JSON JWE with `A256GCM`,
`PBES2-HS512+A256KW` and PBKDF2-HMAC-SHA512 at 600000 iterations.
`--cipher` and `--kdf` assert those fixed identifiers; they cannot select another
algorithm or work factor. Passphrases use exactly one bounded
`--passphrase-stdin` or `--passphrase-file` channel. The adapter validates strict
UTF-8 against Core's 1024-byte limit, preserves newline bytes and disposes the
owned input. Portable recipient creation additionally requires exactly one
`--confirm-passphrase-stdin` or `--confirm-passphrase-file`, bounded identically.
`CryptographicOperations.FixedTimeEquals` checks the exact unnormalized bytes
before keyring creation or immutable publication; both buffers are disposed.
Unlock inputs do not require confirmation. No argv/environment passphrase
channel exists. Answer, credential and confirmation stdin cannot compete;
resealing applies that rule to old credential, new credential and confirmation.

`save` preserves four explicit modes. `compare-only` writes a stripped comparison
baseline, encrypted modes seal an authenticated payload, and `unencrypted-target`
delegates ordinary answers to the existing restricted artifact export path.
Encrypted saves require a caller-selected nonempty `--environment-context`
bounded to 256 characters and bind it into the authenticated payload without a
fabricated default. Comparison saves accept the same explicit context.
Device-only encrypted save requires `--acknowledge-device-only`. Creation and
lookup are separate keyring operations; reopening uses lookup only and never
manufactures a replacement credential. Immutable opaque profile/snapshot names
and native publication belong to the store. Unsupported hosts refuse without an
ordinary-file fallback. The publication ledger preserves installed/unknown
outcomes through later failures. A saved profile does not establish target
readiness or acceptance.

`list` pages unverified discovery metadata. `inspect` and `slots --action inspect`
admit only bounded container structure and report unauthenticated recipient
counts and the fixed policy. `unlock` authenticates and emits safe status only.
Core owns the authenticated embedded historical schema and its joint binding
with target definitions; encrypted planning and adoption do not require an
external historical copy. Optional supplied history must match.
Comparison baselines can be planned
with `--comparison`; they cannot restore secrets. Missing independently held
commitment keys do not establish protected equality.

For `--baseline` comparisons, optional `--source-definition` describes the
before baseline, not the current encrypted profile. Core validates that distinct
binding and reports supported comparisons unavailable when source evidence is absent.

`adopt` validates optional supplied historical evidence through `DefinitionRegistry`,
then passes only caller-supplied public/replacement answers to
`ProfileCompositionInput`. `ProfileArtifactComposer` consumes retained values
inside that disposable scope. Its output crosses `WriteToNativeSaveAsync`
directly into the deliberate restricted writer; no retained plaintext
`AnswerSnapshot`, preview or ordinary answer dump is constructed.

`slots --action reseal` authenticates the old snapshot and seals a new immutable
snapshot with the new portable passphrase. Old files remain unchanged and retain
their old recipients. `recovery-check` uses `ProfileRecoveryVerifier` with
independent portable credentials and a separately trusted `--expected-digest`.
When the trusted reference includes a device recipient, supply its routing UUID
with `--device-recipient-id`; this is metadata, not a key or proof of recovery.
Verification covers only that selected recipient and exact snapshot. No keyring
provider is used by this check.

Machine receipts contain opaque identities, fixed codes and ciphertext digests,
never credential values, answer values or physical paths. Logical JSON Pointer
locations identify schema or safe reference metadata, not filesystem locations.
The generated schema admits encrypted/comparison profile artifact receipts.
Discovery has no established file digest; blind adoption omits the plaintext
artifact digest. Both routes prohibit that field, while save receipts retain
the ciphertext/comparison-file digest needed for exact-copy references.
Generator order remains schema, ratchets, then command reference; `targetApply`
stays false. Focused tests exercise application sinks, actual executable
stdin/stdout/stderr and supported-host immutable publication. Those checks do
not qualify an OS keyring, another host, backup retention or secure erasure.

### Schema-driven secret operations

`SecretCommands` registers `secret generate` and `secret derive` with explicit
definition, literal pointer, contextual answers and a fresh output destination.
`CliSecretHandlers` uses Core admission, contextual node validation,
`SecretGenerator` and `SecretValueValidator`. CLI retains its Core/Artifacts-only
dependency direction; interactive operation generations remain in Presentation.
No independent algorithm policy or ambient input discovery belongs to this adapter.
Explicit generation replaces a leaf omission through the ordinary answer edit;
omitted ancestors remain ineligible, matching the interactive workspace contract.

`ICliWriter.CheckArtifactDestinationAsync` performs a disposable protected
preparation before expensive generation. This rejects detectable destination and
platform failures without publishing a file. Actual publication repeats the
create-only boundary so the check grants no authority across races.
Entered secret input uses `CliInputBuffer`, strict UTF-8 and a 64 KiB ceiling.
Temporary decoded characters, serialized answers and plaintext sidecar bytes are
zeroed in `finally`; immutable JSON/string copies cannot promise total erasure.

Generated-input hashes/digests require a distinct original-password destination.
The handler reserves both logical artifact receipts before writing, records the
sidecar outcome before attempting answer publication, and retains that outcome
through exceptions, cancellation and delivery failures using `CliOutcomeLedger`.
The input workspace is never modified. A failed second write does not remove
the only original password. Secret-family artifacts have no serialized `digest`;
the machine serializer and 0.0.1 schema enforce this boundary independently of the handler.
Readiness describes the resulting workspace, including unrelated missing values.

`CliCommandRegistry` declares the public command tree and typed settings;
strict Spectre binding is the sole grammar authority. It admits `--option=value`
and `--option value`, ordinary `-` values and the `--` option terminator, with
strict command/option case and repeated bundle `--artifact`. The terminator does
not admit undeclared positional operands. Framework-owned `cli`/`export` routes
are not public commands.

`CliArgumentPreflight` is not a second parser. Its checks are limited to
bounded arguments, control characters, mode selection/conflicts, public-route
admission and duplicate-singleton gaps. After Spectre binds settings, typed
`ValidateInput` checks operation requirements, explicit file/stdin intent and
revision/format constraints before any I/O. Binding and validation failures map to
fixed value-safe codes rather than leaking framework diagnostics. No secret-word
substring filter rejects filenames or admitted IDs, and no ambient environment
enumeration supplies inputs or rejects an invocation.

`CatalogueItemSettings` and `ArtifactImportSettings` validate field options
with `DefinitionFieldId.TryParse`. Malformed IDs yield `catalogue-key-invalid`
or `identifier-invalid` before file access. A well-formed ID still needs a
match in the selected definition. The catalogue reports `catalogue-key-unknown`
for a missing field. Import requires a string field that the artifact copies
and checks its state in the validated answers. The command carries typed
IDs until rendering writes their canonical strings.

`CliInvocation(arguments, mode, io)` has no environment constructor argument.
The former `SetupCliEnvironmentPresence` is removed without a compatibility adapter. Answers
come only from explicitly selected bounded files or redirected stdin. Removing
ambient/substring filtering does not relax definition admission, path/control
checks or protected output, and actual private values still do not belong in
arguments, filenames or identifiers.
Both invocation admission and preflight bound arguments to 256 tokens, 32,768
aggregate UTF-8 bytes including one separator byte per token, and 4,096 characters
per argument. Artifact IDs remain bounded to 128 admitted ASCII characters.

### Help and human rendering

Root, branch and leaf help use Spectre's command model without requiring operational
inputs or reading files/stdin. `CliHelpProvider` produces a typed help view
for machine mode: `scope` (`root`, `branch`, `leaf`), `commandPath`, public child
`commands` and `options` (`name`, `requiresValue`, `repeatable`). Machine root help
uses `cli`/`help`, branch help uses the selected family/`help`, and leaf help retains
the actual route. The root result identifier does not expose a `cli` command.
Help has no successful `definition check`/`build` compiler-version handshake.

Human help keeps standard Spectre formatting through the injected console and
goes to stdout. Human failures go to stderr. Public catalogue artifact stdout is
not contaminated by status text: human status goes to stderr when `--output -`
is selected. Human result content uses safe `Text`, not markup interpretation;
machine mode never scrapes human help or emits its formatting.

Root mode switches may precede the command (`--machine doctor`) or follow it
(`doctor --machine`). Preflight retains duplicate/conflict checks before dispatch.
Arguments rejected by the bounded invocation constructor use the same delivery
boundary as other usage failures, without fabricating a different command.
Diagnostic producers supply JSON Pointers directly; rendering validates pointer
syntax without interpreting dots in property names as path separators.

Each invocation captures an immutable culture snapshot. Human result labels,
guidance and status descriptions use the CLI-owned `CliStrings` English/Arabic
resources with English fallback; count formatting uses that invocation's culture.
Embedding callers can supply a culture explicitly without changing process-wide
state. Machine codes, identifiers, schema output and envelopes remain unchanged.
Spectre's command-help formatting remains framework-owned.

### Bounded operation execution

`CliIo` requires separate `ICliAuthoringFiles` authority in addition
to private artifact I/O and safe output writers. Program explicitly constructs
`PublicDefinitionFiles`; embedders must supply the capability and non-authoring
fixtures reject access. All definition discovery, bounded reads, existence checks
and staging, including schema-reference reads, cross this invocation boundary.
No source handler falls back to ambient `File`/`Directory` or concrete helpers.
Public preparation separates stage, commit and disposal. Changed `definition
revise` output is a separate create-only candidate; source bytes are never
replaced. This grants neither captured-handle/root authority nor target apply
permission.

`CliIoOperations` reads bounded bytes, admits a local definition using
`DefinitionCodec`, rejects duplicate answer properties and snapshots JSON
answers with `AnswerSnapshot`. `CliArtifactHandlers` uses
`DefinitionValidator`, `DefinitionArtifactComposer` and the bounded
`DefinitionImport` inverse. `CliArtifactInspection` coordinates inverse
assessment and comparison. `CliArtifactEquivalence` owns format-specific
comparison. `CliArtifactBundleHandler` publishes complete and deferred
bundles through the same receipt ledger after their distinct admission checks.
No compiled target DTO, catalogue or transport participates.
For ordinary artifact operations, input represents answers. `artifact
check-existing` and `artifact prefill` instead read a local projected file for
one selected artifact. `DefinitionImport.Inspect` owns recovered evidence and its
detached value-free report; `AssessAutofill` on that owner rechecks the current
snapshot. The bounded Core projection capability determines supported inverses,
including structural literals, fixed lists and lossless one-to-one repeats.
Unknown, incompatible, inactive, invalid or conflicting input rejects strict
autofill atomically. Missing fields stay missing; this does not establish full
native readiness or target acceptance. `--answers` on these two operations is
an optional existing answer workspace, and `prefill` writes one new restricted
answer snapshot to a create-only destination. Its values never enter the
machine envelope.

Deployment recipes and component scopes use the definition's ordinary answer
selectors, not CLI flags or a separate configuration channel. Core resolves
their initial values, explicit assignments and omissions before requiredness.
`CliArtifactHandlers` composes against the resulting selected-scope readiness;
an export subset does not narrow that validation scope. Both single-artifact
and bundle requests reject destinations outside the admitted current context,
and inactive retained answers never become output solely through retention.

For deployment-aware inverses, `compare`, `check-existing` and `prefill` pass
the captured `--answers` workspace to Core inspection. Public controller
values establish inverse context without promoting private answer values to
authority or guessing selectors from imported keys. The selected artifact's
environment dialect also governs proof comparison of prepared dotenv input.
Inspection without a resolvable context fails closed. Definitions without
deployment metadata retain their ordinary inverse behavior.

`artifact compare --definition <local> --artifact <id> --input <existing-file>`
uses Core inspection directly and disposes the owned assessment and input buffer.
It writes no artifact or answer snapshot. Its detached `assessment` contains
definition/artifact identity, compatibility, coverage, inventory, autofill
eligibility, retained count and, only for complete inventories, exact total.
It has no candidate, private bytes, closure over values or correction token.
Root completion comes from inspection, not exit-zero inference; preparation is
`not-evaluated`, readiness is `unassessed`, and target acceptance remains
`unassessed`. Malformed/admission refusal exits 65, unsupported inverse 4, known
changes 2 even with incomplete coverage, otherwise incomplete coverage/evaluation
3, and compatibility 0. Usage/I/O/cancellation retain 64/74/130.
Host-specific imports must describe their fields/request projection as data.
For ordinary artifact operations such as `open`, `validate`, `format` and
`export`, `--answers` means input is a prepared artifact and the answers provide a
recomposition proof: bounded Core JSON/YAML normalization, dotenv parsing, or
exact Markdown comparison checks it against the composer's output. A mismatch
returns data failure without publication. Formatting writes canonical composer
bytes rather than copying untrusted input. Artifact-source diff compares the
bounded baseline with the proven candidate; it never claims target acceptance.
Import-semantic artifacts publish only through `artifact import`; other write
operations reject before reading answers so they cannot bypass revision binding.
`open` and `validate` compose without writing; `coverage` derives required/provided
facts; `diff` compares composed bytes without value disclosure.

`artifact bundle-check` and `artifact bundle-create` take repeated `--artifact ID`
options (at most 64) and one answer snapshot. CSV `--artifacts` is removed without
an alias. Core composes the selected
artifacts in definition order with an aggregate byte limit before native output.
Import-semantic artifacts are excluded so a bundle cannot bypass explicit
revision binding. The check reports local composition metadata only. Create
passes the complete ordered bundle through `ICliWriter.WriteBundleAsync` to
`ProtectedArtifactBundlePublisher`: all destinations are prepared before the
first commit, then create-only commits may leave a written prefix if a later
race or I/O failure occurs. The machine envelope reports the full ID, established
digest, sensitivity, path intent and value-free write status per selected artifact;
it never includes filenames, directory paths or bytes. Dry run
composes but does not preflight destinations or write. Partial publication is
an unsuccessful exit and does not roll back already written files.

The bundle writer forwards established native outcomes to the invocation ledger
as they occur, before returning its aggregate result. An unexpected later exception
therefore cannot erase a known written prefix. Entries with no established outcome
remain `unknown` after publication starts; exceptional cleanup remains `unknown`
unless its result is established. A normal aggregate result still distinguishes
untouched `not-attempted` destinations from uncertain publication.

If cancellation interrupts a commit before an installation result is available,
the scalar writer checks `ProtectedArtifactPreparation.CommitStarted`. The bundle
writer carries `ProtectedArtifactBundleOutcome.IsUnknown` through the observer
and the aggregate result. A lost commit response produces an I/O failure with
`unknown` installation and verification. Later destinations that the publisher
confirms it never reached retain `not-attempted`.

Import preparation requires declared import semantics, an explicit expected
revision and a declared string revision field. The selected projection must copy
it unconditionally to a root object member, and validation must confirm it is
active/provided/valid. A conflicting answer rejects. This intentionally rejects
unsupported revision shapes rather than pretending a revision check happened.
Target integrity validation is not duplicated here.

## Publication and machine output

`CliCommandResult` snapshots diagnostics and receipts at initialization.
Machine projections also snapshot incoming lists, and `CliMachineSchema`
clones its JSON document so serialization can outlive the source document.
Coverage and readiness belong to the result. Each artifact carries its own
identity, write status, installation and verification facts. An explicit
publication outcome takes precedence over the initial state inferred from
the artifact kind and destination.

`ICliWriter.WriteArtifactAsync` has no default plain-file implementation.
The native adapter calls `IProtectedArtifactWriter.PrepareAsync(kind, path,
bytes, cancellation)` and commits the preparation once. Public catalogue stdout
uses `ProtectedArtifactWriter.WritePublic`. Answer-derived output is classified
restricted before any writer invocation; stdout rejects even on dry run.
Linux create-only owner-only protection and platform rejection remain writer-owned.
No insecure fallback or network apply exists.

`CliOutcomeLedger` retains established publication facts independently of
the command exit. `CliResultPlan` seals and sizes the mandatory result
before effects, reserving bounded outcome slots and optional-detail space.
An impossible response budget rejects before publication, rather than publishing
and then discovering that the receipt cannot fit. The normal maximum is 65,536
UTF-8 bytes including its trailing LF, not a character count; `MaximumOutputBytes`
names that boundary. Definition maxima are not reduced to make results fit.

The single `CliMachineEnvelope`, serialized with source-generated
`CliJsonContext`, separates root `completion`, nullable/unassessed
`preparation`, `targetAcceptance: "unassessed"`, `cleanup` and `delivery: "attempt"`.
Local preparation does not grant target acceptance, and receipt delivery cannot
self-attest acknowledgment inside those same bytes. Root coverage has exact
covered/missing counts plus a sanitized-view SHA-256 digest; readiness has state
and missing/blocked counts. Per-artifact coverage/readiness arrays are not emitted.
Every output ledger entry retains its full ID, established digest, sensitivity,
path intent, write status and independent `installation`/`verification` facts.
Known `written`, untouched `not-attempted` and
indeterminate `unknown` outcomes survive later failures; unknown is never inferred
to mean not-written. Conflicts, blocked destinations and failed commits retain
their specific statuses. Cleanup failure is independent of publication success.

`CliPublicationOutcome.Result` carries the immutable
`ProtectedArtifactCommitResult` directly, never a status-only compatibility map.
Native installation is recorded immediately after the successful Linux link,
before inspection or a fault hook. `SystemWriter` preserves `EstablishedResult`
on every commit exception, not only cleanup failure. The ledger reads
`InstallationEstablished` and `VerificationSucceeded` independently of `Status`;
an installed result with `TargetChanged` is `written`, `established`, `failed`,
not a pre-install conflict. It fails the operation and stops the following bundle
output. Earlier failure takes precedence over later cancellation.

The mandatory artifact fields have closed vocabularies:

- `installation`: `not-applicable`, `not-attempted`, `not-established`,
  `established`, `unknown`.
- `verification`: `not-applicable`, `not-attempted`, `succeeded`, `failed`, `unknown`.

An unattempted native output has both facts `not-attempted`; a native refusal has
`not-established`/`not-attempted`; an indeterminate invocation has
`unknown`/`unknown`. An established installation has `succeeded` or `failed`
verification. Failed includes interrupted/uncompleted post-install inspection;
it does not assert that a missing or replaced destination still has its original
identity. Neither successful verification nor the content digest promises ongoing
integrity. Cleanup is reported separately even when verification succeeded.

Public stdout has `DeliveredToStandardOutput` rather than a fabricated native
commit result. Its two native facts are `not-applicable`, as are read-only output
descriptions and the separate public authoring-file workflow. `writeStatus`
continues to describe delivery/refusal but cannot substitute for either native
fact. New fields are mandatory; consumers migrate directly without a legacy
alias or inference from `Written`. Capacity reservation includes the largest
fact strings before publication, and the independent specification/verifier
checks both vocabulary and impossible combinations, including stdout claims.

`CliApplication` is the sole renderer/emitter. Runtime delegates return/store
typed results; Program does not reopen stdout or emit fallback JSON. Delivery
starts before the first write. Healthy machine delivery produces exactly one
UTF-8 JSON line without BOM/ANSI; failed delivery returns 74 with fixed best-effort
stderr diagnostics, even if stderr also fails. No appended envelope, rollback
claim or automatic retry follows partial stdout. Process exit is separate transport
evidence; consumers must inspect established outputs before replaying a failed write.

### Async lifetime and owned input

The cooperative lifetime contract replaces the embedded synchronous entrypoints;
callers migrate directly, without compatibility wrappers:

- `CliApplication.RunAsync(invocation, cancellationToken = default)` returns
  `Task<CliExitCode>`.
- `ICliInput.ReadAsync(path, maximumBytes, cancellationToken)` returns
  `ValueTask<CliInputBuffer>`. The disposable buffer owns its `byte[]` and
  clears it on disposal; the consumer must dispose it even when parsing fails.
- `ICliWriter.WriteAsync(..., cancellationToken)` returns `ValueTask`;
  `WriteArtifactAsync(..., cancellationToken)` and
  `WriteBundleAsync(..., cancellationToken)` return
  `ValueTask<CliPublicationResult>`, preserving completion, publication and
   cleanup facts rather than discarding them in an exception path.

Embedded bundle writers also accept an outcome observer and report established
per-artifact facts before later work can throw. Migrate implementations directly;
there is no overload that silently drops those observations.

`Program` owns one invocation CTS, the Ctrl+C subscription and, on Unix, the
SIGTERM registration. It disposes registrations and the CTS on exit. Repeated
signals request the same work cancellation without new output. The installed
Spectre.Console.Cli 0.56.1 `RunAsync(args, token)` and
`AddAsyncDelegate<TSettings>` carry the work token through binding/execution,
family handlers, bounded file/stdin and source/schema reads, and native
preparation/commit. Spectre's cancellation exit is explicitly 130. No `Task.Run`,
blocking `GetResult` bridge or synchronous public execution wrapper is retained.

Reads enforce the byte cap while streaming, including non-seekable input, rather
than trusting stream length. Native `SystemInput.ReadAsync` rejects `-` unless
`Console.IsInputRedirected`, before opening or reading stdin. The resulting
`IOException` maps to safe I/O failure (74) through the ordinary single emitter;
there is no prompt or terminal-read support. Unix pipes use the existing async
standard-stream adapter with owning handles so disposal completes after
cancellation; non-pipe descriptors retain the Console stream fallback.
Original and scratch byte buffers owned by the CLI
are cleared on every exit path, and native preparations are disposed even when
parsing, outcome observation or cleanup fails. Cancellation is checked between
bounded CPU stages and before commit; it does not promise immediate interruption
of parsing or erasure of immutable JSON/string allocations.

`CliApplication` makes its sole final-delivery attempt under a distinct,
bounded delivery token, not the cancelled work token. Delivery failure returns
74 even when operation or cleanup also failed. Otherwise cancellation returns
130 unless an earlier operation/cleanup failure already determines completion;
later cancellation must not mask that failure. Ledger facts are independent:
established writes survive cancellation, untouched outputs remain not-attempted,
and unknown publication never becomes an inferred not-written result. Forced
kill, OS crash and non-cancellable native I/O cannot guarantee cleanup or delivery.

Linux native process tests hold stdin open and establish pipe consumption before
sending SIGINT/SIGTERM, including repeated SIGTERM and broken-stdout delivery
precedence. A real `/usr/bin/script` pseudo-terminal qualifies immediate terminal
stdin rejection without EOF; only its CRLF transport conversion is normalized
before machine-contract verification. Shell-redirected regular-file stdin/stdout
qualifies native artifact bytes and a single machine receipt, not cancellation
of a stalled filesystem call. Other hosts' signal behavior remains unqualified.

Public `definition build` also prepares all canonical-definition/optional-ID-map
outputs before ordered commits. This is not a transaction: later failure preserves
the earlier canonical write and its ledger entry. Public authoring writes remain
separate from the native restricted-artifact authority.

Definition metadata IDs are admitted data; free-text titles/help/defaults/choices
never enter public catalogue output. `describe` adds only booleans indicating
metadata presence. Successful preparation deliberately remains
`host-validation-required`: exit 0 is local success, not permission or acceptance.

### Sanitized diagnostics and detail continuation

`definition inspect` is a registered read-only authoring operation with dedicated
`DefinitionInspectSettings`. It accepts source/root discovery and offset/limit/
expected-detail-digest options in both human and machine modes. It uses only
`ICliAuthoringFiles.DiscoverSourceAsync` and bounded `ReadAsync`; it branches before
revision-anchor access and build publication. No answers, native output, or
Presentation dependency belongs to this route.

`CliDefinitionDiscovery` builds a combined inventory from admitted
`DefinitionOutputSelector.Options`, `DefinitionOutputOption.NextActions` and
`DefinitionNode.PresentationMetadata.SuggestedSource`. Traversal covers properties,
items, additional properties and variants. Source locations use the immutable
`DefinitionSuggestedSource.Location` API; no second metadata parser is involved.
Static schema pointers escape property names with RFC 6901 `~0` and `~1`.
`CliDefinitionLintHandler` shares that traversal. The `--quality` option adds
authoring advisories. Independently, `--strict` makes reported warnings fail
the command with data exit code 65.
Inventory IDs equal the item's schema pointer and sort ordinally across all kinds.

`CliMachineWorkflow` snapshots page items. The closed item vocabulary contains
kind, ID, schema pointer, condition presence and kind-specific option IDs, target
option, priority, source/target schema pointers or artifact count. It never carries
titles, descriptions, predicates, initial values or answers. Counts distinguish
options, next actions and suggestions; total and retainedCount are exact.
The digest is SHA-256 over `workflow`, a NUL separator and the canonical definition
digest. It binds the complete public definition, without hashing private input.
It is a continuation identity, not publisher authentication.

Inspect pages default to 16 and cap at 32. Its nonnegative integer offset is
validated against the actual full inventory, independently of the diagnostic
detail offset cap. Checked arithmetic computes terminal and nextOffset.
Noninitial pages require the matching expected digest; any supplied mismatch
returns `workflow-digest-mismatch`. Out-of-range offsets return
`workflow-offset-invalid`. The existing serializer measures envelope bytes,
including framing, against the invocation output limit. Pages shrink from the
end until they also fit 8,192 serialized workflow bytes; an entry that cannot fit
returns `workflow-item-unencodable`. No truncation changes the retained inventory.
`CliHumanOutput` displays the same fitted structural page and continuation data.
`CliCommandSchemaMetadata` owns the workflow schema and operation restrictions;
its generated schema and command reference must be refreshed together.

Diagnostic `path` uses bounded RFC 6901 pointers, with an empty pointer for the
document root and `~0`/`~1` escaping for member tokens. Optional numeric `line`
and `column` are one-based; column counts Unicode scalars. `byteOffset` is
zero-based in the original UTF-8 source. The current slots do not implement deferred
Core source mapping or repair. No raw exception, answer value or private path is
part of the machine view.

At most 16 diagnostic examples are inline. Examples and any requested detail page
share one 8,192-byte optional budget. `diagnosticsTotal` and `diagnosticsOmitted`
remain exact, and specific publication/cleanup error codes remain reportable
without replaying effects. Detailed lists are not repeated in every artifact.

`--detail diagnostics|coverage|findings`, `--offset` (0–4,096, default 0), `--limit`
(1–32, default 16) and `--expected-detail-digest` are admitted only by read-only
`definition check`, `definition lint`, `artifact validate`, `artifact check-existing` and
`artifact bundle-check` and `artifact compare`. Findings detail requires an
assessment. A page includes kind, offset, requested limit, retainedCount,
returnedCount, nextOffset, terminal, digest and separate diagnostic, coverage and
finding arrays. Only the selected kind is populated. Complete inventories also
carry exact total; stopped inventories omit total and expose a retained-count
lower bound. Every retained finding is addressable, including beyond offset
2,048. The terminal offset equals retained count and returns an empty terminal
page. Byte limits can return fewer entries than requested; advance by nextOffset,
which equals offset plus returnedCount, never the requested limit. Terminal
pages set nextOffset null. Empty nonterminal pages reject explicitly with
`detail-item-unencodable`; out-of-range offsets reject. The ordinary operation exit
continues to describe validation, not just page retrieval.

Noninitial pages require the expected digest; any supplied mismatch rejects with
`detail-digest-mismatch` and performs no publication. The digest binds the public
definition digest, operation, selected IDs and sanitized structural/status view,
including covered/missing IDs, safe diagnostics and canonical ordered assessment
facts/findings. Findings order by classification, code, schema and source coordinates.
It never hashes private answers or persists them. Same-view private-value changes
need not change it; this digest is not authentication or a private file digest.

Machine 0.0.1 diagnostics carry mutually exclusive optional `source` and
`correction` objects. `CliDefinitionHandlers` preserves compiler codes and
public source-map coordinates; importer keyword codes are lowercased to the
machine code vocabulary. `CliResults.Diagnostic` converts Core correction
tokens without recovering private map keys. `CliMachineOutput` sanitizes
and bounds both before hashing their serialized structure into the detail
digest. Pointers retain a safe ancestor within 256 characters; corrections retain
at most 32 typed segments and 256 aggregate declared-name characters. The input
revision fences correction use. Source offsets are one-based line/column and a
zero-based document index; collection coordinates are zero-based ordinals.
Cross-field diagnostics project the rule's admitted `constraintId`, preserve its
`severity`, and retain up to 16 safe `targets`. Each target uses the same
revision-bound correction shape and is omitted rather than truncated if it
cannot be represented fully. Both the ID and targets enter the detail digest.
Import findings classify nonblocking relationship warnings as `advisory`.
Assessment findings instead carry `classification`, `code`, optional
`source.ordinals` and optional `schema` (`fieldId`, `relativePath`). Source
ordinals belong only to the assessed file, not current workspace entities.
Schema paths stop at an enclosing ancestor within 32 segments and 256 aggregate
characters; no private dynamic key or value is serialized.

`definition lint` shares check admission and read-only continuation, then emits
warnings for descriptive defaults, advisory formats and absent output update or
restart advice. With `--quality`, it also emits bounded schema-located
quality advisories (`DefinitionQualityLinter`, covering guidance including
conditionally required leaves and unannotated enum choices, secret acquisition,
duplicate choice explanations, format hints, and dense sections over 12
ungrouped required leaves) without inspecting answers. Adding `--strict`
exits with `CliExitCode.Data` (`65`) whenever one or more diagnostics remain.
It caps its report at 4,096 entries including an explicit overflow error.
Malformed JSON/YAML parser failures surface value-free numeric `line`,
1-based Unicode-scalar `column`, and 0-based UTF-8 `byteOffset` coordinates via
`DefinitionAuthoringDiagnostic` without echoing raw parser messages or input.

Top-level discovery replaces `definition schema`:
- `--version` and `info` (`CliBuildInfo`, `DiscoveryCommands`, `CliDiscoveryHandlers`)
  read compiled assembly metadata and `0.0.1` contract constants without invoking
  `git` or accessing user files.
- `schema list` enumerates all six built-in public schemas (`authoring`,
  `runtime`, `answers`, `command`, `fixtures`, `store-curation`) with schema IDs
  and canonical SHA-256 digests. `schema export --kind <KIND>` returns canonical
  schema bytes in text mode (bounded by `CliIo.MaximumBytes`) or one machine
  `schema` payload with profile/capabilities and `0.0.1` contract versions,
  before any authoring or private file authority is consulted.
- `definition describe` (`DefinitionDescribeSettings`, `CliDefinitionDiscovery`)
  pages public declared fields (schema pointer, type, sensitivity, requiredness,
  optional secret policy, and required `outputReach` with stable `never`,
  `conditional` or `always` tokens) and declared artifacts under an 8,192-byte page budget
  (default and max `--limit 16`), requiring `--expected-detail-digest` on
  non-initial pages. Human describe localizes the reach interpretation. The
  machine field is answer-free; it reports routes under declared projection
  guards, not whether an output is eligible or a value has been supplied.
  With `--tag`, `definitionDescription.tag` names the view and the pagination
  digest binds the selector as well as the full definition digest. A valid
  selector with no matching fields returns a labeled empty page.
- `definition answer-schema --tag <SLUG>` labels the output with
  `x-configurator.tag` and gives it a tag-specific `$id`. It reads and admits
  the entire definition, then emits a value-free structural view or refuses
  it with `tag-view-incoherent` before publication. This view does not encode
  Core's runtime predicates or replace full validation.
- `definition diff` (`DefinitionDiffSettings`, `CliDefinitionDiffHandler`) compares
  `--against` (compiled JSON or authoring source) against `--source`/`--root`
  using `DefinitionRevisionComparison.Compare`, emitting `revisionDiff` with
  behavioral vs. display-only counts and up to 256 value-free changes without
  guessing renames or reading answers.
- `definition init --from-env-schema` requires explicit project metadata and
  `--environment-dialect docker-run|compose`. Argument errors are `Usage` (64).
  Known destination/discovery-sibling conflicts fail before the bounded source
  read. Core admission or source conflicts are `Data` (65); an unencodable
  complete receipt is `Io` (74). The optional `envSchemaReport` contains the
  selected dialect and all ordered transformation records (code, original
  class, logical location, numeric origin), independent of the inline
  diagnostic limit. It is absent when there is no complete encodable report.
  The normal machine serializer and receipt reserve gate publication before
  `PrepareCreate(..., acceptIdentical: false)`; the existing ledger records
  publication and cleanup outcomes without dropping the planned report.
- `definition test` (`DefinitionTestSettings`, `CliDefinitionFixtureHandler`) loads a
  bounded data-only fixture file via `ICliAuthoringFiles` and runs
  `DefinitionFixtureRunner.Run`, returning `fixtureReport` bound to
  `(definitionDigest, fixtureDigest, engineVersion, scope)` with `CliExitCode.Data`
  (`65`) for malformed/executable/empty suites and `CliExitCode.Validation` (`2`)
  for failing assertions.
- `artifact bundle-create --draft` (`BundleOutputSettings`, `CliArtifactBundleHandler`)
  wires `DefinitionDraftArtifactComposer.ComposeBundle` while keeping strict
  `bundle-create` fail-closed when required secrets are omitted. Draft receipts
  report `preparation: "incomplete"`, warning `secret-deferred` diagnostics at
  each deferred schema pointer, and per-artifact `completeness` (`"complete"` vs
  `"deferred"`) and `deferredFieldCount` so deferred bundles never imply complete
  readiness.
- `CliInstalledAdoptionTests` runs the compiled standalone CLI executable in an
  isolated temporary directory outside the repository checkout across the full
  maintainer and preparation workflow (`info`, `schema export`, `definition init`,
  `check`, `lint --quality --strict`, `build`, `describe`, `revise`, `diff`,
  `test`, `artifact create`).
- `doctor` (`DoctorSettings`) truthfully reports host capability status (exiting
  `0` with `"blocked"` readiness when `protected-write` is unavailable); passing
  `--require protected-write` fails closed with `CliExitCode.Blocked` (`4`) when
  native protected writes are unavailable. Neither discovery nor `doctor` grants
  revision, publication or target-acceptance authority.

`CliCommandSchemaMetadata.GenerateSchema()` generates the closed
`islamu-configurator-command/v0.0.1` envelope plus registry operation/option metadata.
The generator's `--write` and `--check` locate `Configurator.slnx`; `--stdout`
returns schema bytes without needing a repository checkout.
The native generator writes only `schemas/configurator-cli.schema.json`; the
`RefreshConfiguratorSchemas` packaging stage refreshes only owned packaged schemas.
Product, authoring/runtime, answer, command and Store versions remain `0.0.1`
during development. Obsolete local schemas belong in ignored `schemas/archive/`,
not a compatibility parser or a per-version retirement list.
The independent specification/verifier must migrate with the
compiled schema, rather than using production serialization as its oracle.

The [runtime decision](adr/ADR-cli-command-runtime.md) records result, cooperative
lifetime, explicit-input parsing, help and delivery ownership. Contract tests exercise
the admitted grammar and typed help; native process tests separately exercise
signal handling, inherited environments, stream routing and receipt framing.

Public-file custody, installed discovery/repair, portable skill lifecycle and
installed adoption evidence remain open. The expanded requested target is .NET 10
on Linux glibc/musl x64/arm64, macOS x64/arm64 and Windows 10/11 x64; Windows 7 is
unsupported. Packaging admission is documented separately in [PACKAGING.md](PACKAGING.md);
the expanded actual-host matrix is not qualified, and native
restricted-save qualification remains Linux-only. No non-Linux protected writer,
actual-host equivalence or enterprise certification is implied.

## Invariant disposition and Event handoff

Generic replacements retain command closure, deterministic single framing,
culture independence, bounded I/O, duplicate/control/path rejection, explicit
stdin/output, private stdout refusal, dry-run isolation, native create-only
permissions, no ambient input discovery, safe parse failures,
digest/exit/readiness/schema checks, real composition and explicit revision binding.
Tests exercise actual CLI execution and real native processes/writer behavior,
not mock call counts or source/prose scraping.

The former CLI `EveryPortabilityOperationUsesRealCoreArtifacts` and section-diff
vectors used Event manifest/tenant DTO acceptance. The specialized operator
identity YAML/export/import roundtrip and tamper vectors used Event identity
content digests and revision hashes. Their **target-specific** acceptance/integrity
oracles belong in Event exporter/backend contract tests. They are not claimed as
generic equivalents or silently considered passing here. Generic CLI tests
separately cover projection determinism, canonical JSON/YAML output, revision
injection/conflict/rejection and non-disclosure. Compiled activation/provider
selection remains Event-owned definition data; generic activation/readiness is
Core/CLI tested.
