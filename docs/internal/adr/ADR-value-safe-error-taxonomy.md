# ADR: Preserve failure authority and redact at the producing boundary

> **Status:** Accepted for the development baseline
> **Decision date:** 2026-12-10
> **Owner:** Core, Presentation and client adapter owners
> **Source anchors:** `src/Configurator.Core/Definitions/Diagnostics/DefinitionDiagnosticCodes.cs`, `src/Configurator.Cli/Hosting/CliApplication.cs`, `docs/internal/ERROR_TAXONOMY.md`

## Context

Consumers need actionable failure information without receiving private
answers, filesystem paths, or exception messages. One generic failure flag
would lose the difference between rejection, cancellation, and an effect
that was installed but not verified.

## Decision

Keep outcome vocabularies with the step they describe. Core emits catalogued
definition codes and value-safe logical coordinates. Presentation owns
intake and delivery outcomes. The native writer owns installation,
verification and cleanup facts. The CLI projects them into stable output
categories; UI adapters localize the surrounding guidance.

Expected refusal is a typed outcome when the boundary advertises one.
Throw for programmer errors and unexpected in-process failures. Translate
only at a boundary that owns an actionable public result; document why any
broad catch contains the exception there. Preserve cancellation and earlier
established effects. Do not expose raw exception messages, inner exceptions,
payload excerpts or private coordinates as a substitute for safe projections.

## Consequences

Use the [error taxonomy](../ERROR_TAXONOMY.md) to choose the carrier and safe
coordinates. Test actual output with synthetic private values and prove the
intended code or outcome as well as absence of the private material. This
decision adds no telemetry or remote target authority.
