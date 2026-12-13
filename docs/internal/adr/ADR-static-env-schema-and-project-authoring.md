# Admit environment declarations without running a configuration engine

> **Audience:** Maintainers | Contributors
> **Status:** Accepted design for implementation; not a support claim
> **Owner:** Core
> **Last Verified:** 2026-12-03
> **Source Anchors:** `src/Configurator.Core/Definitions/Admission/DefinitionAdmission.cs`, `src/Configurator.Core/Dotenv/DotenvCodec.cs`, `src/Configurator.Presentation/Workspace/PresentationWorkspace.cs`

An application author can declare a required credential. That declaration
does not authorize Configurator to retrieve the credential, use a value
from the host, or disclose whether the operator supplied it.

## Decision

Use the [static profile v1](../env-schema/env-schema-profile-v1.md) as the
functional contract. Scan the entire bounded input before selecting fields.
Apply file-local defaults and distinguish absence from an explicit empty
literal. A default is not an answer. Refuse an essential rule that cannot
be enforced; return a code and safe location, not the rejected text.
Do not treat an omitted field as a hiding place for a forbidden directive.

| Route | Authority acquired | Authority not acquired |
|---|---|---|
| Scaffold | The maintainer supplies identity and reviews public metadata; produce a create-only source and loss report. | No implicit application values, generated credentials or publisher trust. |
| Local open | Prepare one selected dotenv dialect in a new workspace. Suppress unreviewed descriptive literals. | No release family, history, retained answers, share link or inherited consent, even for identical bytes. |
| Native project | Capture and recheck only the declared root-confined closure. Compile the captured bytes into one canonical definition. | No Browser filesystem traversal, public fragment fetches or guarantee that the tree cannot change after recheck. |

Core admits preparation semantics. Artifacts supplies verified native bytes.
Presentation owns consent, workspace identity and operation retirement.
Protection follows every expression operand and guard. Only an explicit
export writes restricted bytes. Store and registry require a real release
envelope. A prepared output is not evidence that the target accepted it.

## Wire facts and provenance

The [source register](../env-schema/env-schema-rfc-v1.md#external-contracts-and-their-exact-relevance)
identifies each public reference and its limited use (December 2–3, 2026).
The following spellings matter because another author's file or the selected
destination uses them; they are not internal design templates.

| Public source, accessed December 3, 2026 | Interoperability fact |
|---|---|
| [Env-spec syntax](https://varlock.dev/env-spec/reference/) and [root controls](https://varlock.dev/reference/root-decorators/) | Preserve key spelling, `@defaultRequired`, `@defaultSensitive` and the difference between absent and empty. Do not assume a generated starter header. |
| [Item controls](https://varlock.dev/reference/item-decorators/) and [type options](https://varlock.dev/reference/data-types/) | Recognize `@type`, `@required`, `@optional`, `@public`, `@sensitive`, `@internal` and relevant option names only as wire inputs. Recognition does not imply support. |
| [Docker Run](https://docs.docker.com/reference/cli/docker/container/run/#env) and [Compose](https://docs.docker.com/reference/compose-file/container-spec/#env_file) | Omit an unsupplied optional key; never produce a bare inherited key. Preserve literal dollar signs in the chosen consumer. Test file bytes independently of our reader. |
| [RFC 8259 §4](https://www.rfc-editor.org/rfc/rfc8259#section-4) and [RFC 3339 §5.6](https://www.rfc-editor.org/rfc/rfc3339#section-5.6) | Refuse duplicate decoded names before binding; document a bounded timestamp subset rather than promise all ISO timestamps. |

## Alternatives and exclusions

Do not embed the upstream runtime or parser: that would put evaluation and
dependency behavior on the preparation path. Do not infer the dialect,
silently drop unsafe options, or invent an identity for a local file.
Do not interpret section headings as inherited policy. Refuse shell commands,
plugins, regex execution, env-spec imports, remote or home-directory reads,
and ambient environment overlays. No vault clients, runtime injection,
telemetry or target administration. A recognized single-key lookup can
become a blank *application value* only under explicit manual-secret policy;
never retain a locator or request provider credentials.

## Source-free handoff and review gate

The analyst's deliverables are this decision and the local reference.
Give a **fresh implementation session** only these first-party documents,
the approved plan and first-party repository sources. No upstream source,
grammar implementation, AST, tests, copied prose, assets or research
transcripts are in the handoff. Design data structures, control flow,
diagnostics and synthetic expectations independently. Stop and start a
fresh handoff if restricted material enters that session.

Before merge, a reviewer other than the implementer must record the
[AFC/SSO review](../../../.agents/skills/ip-clean-room/resources/sso-and-provenance-review.md):
identify the observable goal, filter out required wire spellings and security
constraints, then compare the remaining discretionary structure and tests.
Record reviewer, date, evidence and pass/redesign/legal-review disposition.
This ADR adds no dependency. Before bundling any data, identify the exact
release, hash, selected files, rights, notice and shipped closure under
[IP governance](../legal/IP_GOVERNANCE.md). Neither review is satisfied by
this design decision or a passing build.
