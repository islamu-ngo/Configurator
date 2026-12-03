# RFC: Admit environment declarations, not a runtime — v1

> **Audience:** Contributors | Integrators | AI agents
> **Kind:** Proposal
> **Status:** Configurator design for review; not an upstream RFC or a compatibility certification
> **Owner:** Core
> **Last Verified:** 2026-12-03
> **Source Anchors:** `docs/internal/CORE_DEFINITION_CONTRACT.md`, `docs/internal/adr/ADR-native-directory-acquisition.md`, `docs/internal/DEFINITION_STORE.md`

**Decision:** treat `.env.schema` as a source of typed declarations. Do not run
a second configuration engine to obtain its values. A local operator can
choose to supply an application value; the source cannot decide to consult
the host environment, load a plugin or log into a vault. The
[v1 profile and worked cases](env-schema-profile-v1.md) describe the observable
contract. This RFC records why particular external proposals do or do not
change it.

## Five upstream discussions worth retaining

These are public GitHub discussions, **not IETF RFCs**. The subjects below
come from the December 2, 2026 research intake; they are not claims about the
threads' current open/closed state or any vendor's shipping roadmap.

| Discussion | Question it raises | Configurator disposition |
|---|---|---|
| [#17 — initial specification](https://github.com/dmno-dev/varlock/discussions/17) | Can tools agree on how to read a declaration while interpreting it differently? | Separate syntax from semantic admission. Recognizing a directive does not make it safe or supported. Use independent accepted/refused cases, not a claim of full language conformance. |
| [#149 — sections and blocks](https://github.com/dmno-dev/varlock/discussions/149) | Should grouping carry meaning beyond display? | Keep display headings inert. Use authored Configurator presentation sections for real grouping; do not infer scope or inherit a security policy from heading depth. |
| [#151 — remote imports](https://github.com/dmno-dev/varlock/discussions/151) | Can referenced schemas be acquired from other locations? | Refuse env-spec imports, even if pinned. A digest checks bytes, not permission to fetch them. Only an explicit native project can declare a bounded local source closure. |
| [#128 — environment schema registry](https://github.com/dmno-dev/varlock/discussions/128) | How can projects discover and share descriptions? | Use the curated Configurator Store for admitted canonical definitions. Do not derive a publisher from a filename or give a standalone file an upgrade history. |
| [#210 — file output](https://github.com/dmno-dev/varlock/discussions/210) | Is an environment value enough to describe an additional target file? | No implicit filesystem effect. A standalone intake has one selected dotenv output. Use an authored Configurator project with explicit artifact bindings for other output formats. |

## External contracts and their exact relevance

| Source | Fact needed for this design |
|---|---|
| [Public syntax](https://varlock.dev/env-spec/reference/), [root decorators](https://varlock.dev/reference/root-decorators/), [item decorators](https://varlock.dev/reference/item-decorators/), [data types](https://varlock.dev/reference/data-types/) | Empty vs absent, directive attachment, sensitivity, requiredness, and static type options. Do not infer the defaults of an unmarked file from a generated starter. Varlock can infer or coerce types; Configurator's proposed implicit string rule is narrower. If that difference would change the intended type or enforcement, report it and require an explicit type rather than claim equivalence. |
| [Docker Run `--env-file`](https://docs.docker.com/reference/cli/docker/container/run/#env), [Compose `env_file`](https://docs.docker.com/reference/compose-file/container-spec/#env_file) | These are **different consumers**. Docker Run accepts bare inherited keys; Compose has quoting and interpolation rules. Never emit an inherited key or reinterpret an operator's literal. The subset is not a shell syntax or a promise to support every Compose mode. |
| [RFC 8259 §4 — JSON objects](https://www.rfc-editor.org/rfc/rfc8259#section-4) | Consumers disagree on repeated names. For compound values reject duplicate decoded names before binding; escaped names that decode identically collide. This is intentionally stricter than JSON's recommendation. |
| [RFC 3339 §5.6 — date and time](https://www.rfc-editor.org/rfc/rfc3339#section-5.6) | Define a lexical subset, not local-time conversion. Use Gregorian dates, uppercase `T`, explicit offset or `Z`, and seconds 00–59. Reject leap-second spellings rather than normalizing them silently. |
| [RFC 9562 §5.4 — UUIDv4](https://www.rfc-editor.org/rfc/rfc9562#section-5.4) | Six bits specify version and variant; 122 bits are random. UUID syntax can validate an identifier but a UUIDv4 generator cannot satisfy a 128-random-bit secret policy. |
| [IANA time-zone database](https://www.iana.org/time-zones) | A named zone is not a numeric offset. Proposed validation uses ordinal names and approved aliases from one pinned, rights-reviewed data snapshot. No OS registry or update during validation; no dataset is bundled here. |
| [JSON Schema 2020-12](https://json-schema.org/draft/2020-12) | Describes the **JSON case catalog** in this packet. It is not the grammar of `.env.schema`, a Configurator runtime schema, or evidence that the planned importer exists. |

## Decisions an implementer must not have to research again

- **Core:** share lowering and semantic admission across scaffold, direct open
  and project composition. Reject an unknown semantic directive anywhere,
  even in an omitted key. Return a bounded, value-free loss ledger.
- **Artifacts:** recheck the native capture and publish those same owned bytes,
  never a later path read. The check is not a filesystem-wide transaction.
  Keep the graph within 64 distinct files including root, depth eight edges
  and 256 total include edges, plus the shared input and lowering limits.
- **Presentation:** the same file reopened is a *new* workspace. A previous
  operation cannot transfer private answers, consent or export authority.
  Preserve the most restrictive sensitivity across all inputs and guards.
- **Delivery:** scaffolds and declared multi-file projects can produce a
  canonical release with real identity. A standalone session cannot.
  One canonical JSON travels to Store/Browser; fragments do not.

## Maintenance and provenance

Edition v1 uses public-interface observations from December 2–3, 2026 and
the local Configurator design. The material and worked examples here are
first-party. Do not cache upstream prose, implementation source, grammar
implementations or third-party tests in this packet. Research and
redistribution are separate permissions; see [IP governance](../legal/IP_GOVERNANCE.md).

Use the local packet for routine planning and test design. Revisit **only
the affected primary source** when adding a directive, altering a default,
changing a consumer dialect, or making a new external support claim. Record
the changed assumption, source and observation date, and add an independent
case. Bump the **reference edition** when an observable expectation changes;
never rename the product schemas or imply that a new upstream version shipped.
