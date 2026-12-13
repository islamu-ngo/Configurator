# Keep client responsibilities separate from configuration semantics

> **Status:** Accepted and implemented, 2026-12-13
> **Owner:** Contributor Experience
> **Source Anchors:** `Configurator.slnx`, `src/Configurator.Catalog.Embedded/`, `tests/Configurator.Architecture.Tests/`

## Context

Building a form previously generated the public catalogue, including for
clients without a discovery UI. Batch commands constructed an interactive
workspace to obtain validation. An editor or window could outlive the
operation that originally owned the displayed data.

## Decision

Core owns the meaning of an answer and the distinction between complete and
deferred preparation. The CLI binds one invocation and keeps its preparation
alive through publication. Presentation alone owns accepted interactive state,
its generation and the decision to adopt a completion.

Desktop owns its HTTP transport behind a consumer contract. Desktop and the
Razor workspace register the embedded catalogue through a Presentation port.
The assembly owning the resources opens its own manifest. Each build selects
the entire current input set. Local opening does not require discovery.

The browser bootstrap stages a separate Core-only Worker. A workspace rechecks
authority before accepting a reply or handing bytes to an export. A cancelled
native save can still have installed a file. Record physical outcomes apart
from the UI generation that can still display them.

## Alternatives and consequences

A project per role would add mapping and packaging work without changing the
custody boundary. Use compiler diagnostics inside a project and exact project
and assembly checks across projects. Keep folders aligned with technical
responsibilities. Conditional resources inside Presentation would make one
assembly identity depend on which consumer built it. A dedicated adapter costs
one build and one test owner but keeps the package boundary observable.

Rebuild consumers together when exported contracts move. Do not retain aliases
or a second routing path. Follow [the dependency table](../GOVERNANCE.md#dependency-rules)
and [package verification](../PACKAGING.md#embedded-definition-store-assets).
Neither successful compilation nor a valid catalogue establishes host acceptance.
