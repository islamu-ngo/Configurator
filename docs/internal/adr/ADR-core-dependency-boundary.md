# ADR: Keep format and cryptographic implementations behind Core contracts

> **Status:** Accepted for the development baseline
> **Decision date:** 2026-12-10
> **Owner:** Core
> **Source anchors:** `src/Configurator.Core/Configurator.Core.csproj`, `src/Configurator.Core/Composition/CompositionYamlParser.cs`, `src/Configurator.Core/Secrets/SecretDerivation.cs`, `src/Configurator.Core/Profiles/ProfileSecretCommitment.cs`, `Directory.Packages.props`

## Context

Every client must admit the same bounded definition and produce the same result.
Moving YAML handling into adapters would duplicate admission rules. Moving
cryptographic primitives to UI projects would make reviewed parameters,
secret handling, and output formats vary across clients.

## Decision

Use YamlDotNet behind Core's YAML input and authoring-location seams. The
library supplies syntax events; Core owns admission, canonicalization, and
the bounded vocabulary. Do not expose library nodes or enable executable
definition behavior.

Use BouncyCastle.Cryptography only for the mechanisms selected by the
[cryptographic contract](../SECRET_CRYPTOGRAPHY.md). Core owns parameter
admission, format selection, and buffer lifetime; consumers receive product
contracts, not library objects. Prefer platform cryptography where it meets
the same independently verified requirements. Do not implement substitutes
for cryptographic primitives.

Keep both packages on the centrally pinned, locked graph. A dependency
change needs compatibility and provenance evidence for the actual published
closure, not just a successful Core compile. This decision does not authorize
runtime plugins, UI dependencies in Core, a remote cryptographic provider,
or a new package distribution.

## Consequences

Every admitted publishing surface carries the reviewed dependency terms and
must preserve the same Core invariants. Compile-time and package-boundary
tests guard that direction. Revisit the dependency if the SDK supplies an
equivalent implementation with compatible format, safety, and host behavior.
