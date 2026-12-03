# Steward brief: propose a static environment-schema profile

> **Audience:** Project Steward | Maintainers
> **Status:** Draft for review, not sent
> **Owner:** Project Steward
> **Last Verified:** 2026-12-03
> **Source Anchors:** `docs/internal/adr/ADR-static-env-schema-and-project-authoring.md`, `docs/internal/env-schema/env-schema-profile-v1.md`

**Review window:** December 4–7, 2026. **Channel:** `hello@varlock.dev`,
the general address on the [official contact page](https://varlock.dev/contact/),
checked December 3. Address the note to Theo Ephraim and Phil Millman.
The [December 2 invitation](https://blog.cloudflare.com/varlock-joins-cloudflare/)
is a reason to introduce ourselves, not evidence of a partnership. This
packet authorizes no email, post, external PR or legal commitment.

## Introduction draft

**Subject:** Could a static reader share env-spec test cases with you?

Hi Theo and Phil,

I’m writing from ISLAMU, a Belgian non-profit in formation. Configurator is
our MIT-licensed, pre-release `0.0.1` tool for preparing configuration offline.
We’ve drafted a profile for readers that can validate a declaration but
cannot run commands or look up a secret. Would that perspective be useful
in the standards discussion?

We’d like two readers to be able to compare results without sharing a parser.
For example, one neutral JSON case could distinguish an absent answer from
a supplied empty string; another could check that a public-looking value
derived from a secret stays protected. Each would give inputs and observable
results, without prescribing either reader’s internal model.

Three questions we could help test: Can a display group be moved without
changing which fields inherit a policy? Can a tool state exactly which offline
validators and minimum protections it enforces? Could the cases and their
review process be maintained independently of any one vendor or language?

If there’s a useful place for a short profile note, please point us to it.

## Optional public discussion draft

For [discussion #149](https://github.com/dmno-dev/varlock/discussions/149),
check the thread again before proposing anything:

> If a section is only a display group, moving a declaration across its
> boundary should not change requiredness or protection. If a section is
> meant to carry policy, what should a reader that understands only display
> grouping do? We would prefer an explicit refusal to a successful import
> that quietly weakens a field. Could a pair of cases distinguish those
> outcomes without choosing a particular spelling for the grouping syntax?

## Follow-up decision

No introduction has been sent, so the follow-up clock has **not started**.
If the Steward sends an introduction, record the actual send date and review
one follow-up **2–6 weeks after that date**. Without substantive new evidence
or a useful question, send nothing. Silence is neither endorsement nor consent
to mention a collaboration.

- **If Tier 1 is verified:** offer a synthetic input, exact command, dialect,
  expected output bytes, loss ledger and a refusal that leaves no destination.
  Identify the tested revision; do not describe the demo as a release.
- **Otherwise:** offer the [profile note and design examples](env-schema/env-schema-profile-v1.md)
  as a proposal only. Suggested line: “Our design distinguishes an explicit
  empty value from an omitted one. Would a language-neutral case for that
  distinction be useful before either side adopts a shared suite?”

Before any external use, recheck status, public recipients, maturity and
licensing language with the Steward. No implementation parity, certification,
hosted demo or commitment to govern a standard is claimed.
