# ISLAMU Event Configuration & Bounded Schema Redesign — Provider-Responsibility Assessment

Last Updated: 2026-12-01

## Review Metadata
- Mode: planning
- Subject: Cross-repository redesign of ISLAMU Event's authentication and deployment configuration contract (Option A) paired with Configurator's bounded cross-field constraints, extended predicates, standard RFC 7517 JWKS secret policy, Two-Axis `ChoiceCards` + Switch UX (Option 1), and canonical `islamu-event` revision 9 renewal
- Workstream: event-configuration-and-schema-redesign
- Report kind: implementation-planning assessment
- Report revision: event-config-schema-ivsd-r1
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-01
- Reviewed input: `event-configuration-and-schema-redesign` plan/context/tasks triad revision 1 against Configurator `main` working tree (`examples/islamu-event` revision 8, digest `1c5c02326014708b23053526ce7e7d4402539fad983d4e16b9539d247ea2e286`) and sibling Event `develop` (`1c8ad8cb1c`)
- Supersedes: none

## Executive Summary

Self-hosting operators configuring ISLAMU Event today face three intersecting reliability and custody hazards. First, the current `islamu-event` definition (revision 8, 605 fields) scatters authentication across four top-level objects in three sections and permits an invalid configuration (`authenticationProvider: "atproto"` with `atproto.loginEnabled: false`) that crashes Event on startup, while leaving provider secrets and advanced subtrees active across disabled providers. Second, 19+ public identifiers (such as Keycloak endpoint, realm, and client ID, S3 bucket/endpoint/region, and SMTP host/port/username) are misclassified as `secret`, forcing operators through secret-consent friction and password masking for non-secret endpoints while leaving genuine cryptographic keys (`AUTHENTICATION_LOCAL_JWT_KEY` and HMAC keys) without typed generation or length/encoding validation. Third, Event's own environment contract conflates AT Protocol into both a 3-way primary provider enum and a separate boolean toggle, duplicates Keycloak client ID spellings, omits 92+ active environment variables from `configurator.yaml`, and lacks automated CI drift protection.

The approved plan resolves all three layers together (Option A + Option 1): (1) extend `Configurator.Core` with bounded, data-only cross-field constraints (`x-configurator.constraints`), set/comparison/reference predicates, conditional output bindings, standard RFC 7517 `jwks` secret encoding, and `ChoiceCards` / `CheckboxGroup` presentation widgets across Browser, Desktop, Terminal, and CLI; (2) modernize Event's `.NET 10` authentication options into orthogonal `Authentication:CredentialAuthority` (`local | keycloak | none`) plus `Authentication:Atproto:Enabled` (`true | false`) with a single fail-closed `IValidateOptions` startup gate, unified `KEYCLOAK_CLIENT_ID`, explicit `ATPROTO_PUBLIC_URL`, and removal of retired keys; and (3) author canonical `islamu-event` revision 9 (with full progressive disclosure, corrected types/sensitivities, typed crypto policies, `$defs`, collapsible `groups`, three operator journeys, Arabic parity, immutable Store history `releases/1..8.json` + append-only `9.json`, and an Event CI environment-parity test).

This assessment establishes five provider-responsibility findings (`IVSD-F001` through `IVSD-F005`) and linked mitigations (`IVSD-M001` through `IVSD-M005`), revalidated against the completed triad. `Report status: current` and `Disposition: plan-aligned` confirm every material responsibility maps to normative scenarios and execution tasks; this assessment does not grant user implementation approval, runtime proof, security certification, or any religious-legal ruling.

## Scope

Provider-controlled decisions across:
1. **Configurator repository (`/home/amir/ISLAMU/Github/Configurator`):** Bounded schema admission, cross-field constraint evaluation, predicate operators, conditional output lowering and strict-import refusal boundaries, RFC 7517 `jwks` secret material generation/validation, `ChoiceCards`/`CheckboxGroup` widget rendering and accessibility in Browser/Desktop/Terminal/CLI, generated editor/CLI schemas, `examples/islamu-event/` conformance fixture, append-only `store/islamu-event/releases/9.json`, and dual public/internal documentation.
2. **Companion Event repository (`/home/amir/ISLAMU/Github/Event`):** Runtime `.NET 10` authentication options (`Authentication:CredentialAuthority` + `Authentication:Atproto:Enabled`), startup fail-closed validation, unified Keycloak client ID and ATProto public URL resolution, single-key RFC 7517 JWKS acceptance alongside strict multi-key overlap-rotation status enforcement, Blazor onboarding/admin UI alignment, Compose/AppHost/`.env.example` cleanup, canonical Event-owned `configurator/definitions/islamu-event/configurator.yaml`, and CI environment-parity enforcement.

Out of scope: Event live deployment/apply authority from Configurator, hosted definition store signers or release promotion, Event multi-provider database runtime migrations, and user-owned strategy documents (`docs/internal/universal-configurator.md`, `docs/internal/go-to-market.md`).

## Claim Boundary

Evidence reviewed consists strictly of static repository source inspection across Configurator (`main`) and Event (`develop` `1c8ad8cb1c`) plus neutral clean-room industry specification research on 2026-12-01 (JSON Schema 2020-12, Kubernetes CRD declarative validation patterns, enterprise IAM multi-IdP practices, RFC 7517 JWKS). No product builds, unit tests, browser sessions, or live Event container startups were executed during planning (`global.json` in both repos pins `.NET SDK 10.0.404` while `/usr/share/dotnet/sdk` currently provides `11.0.100`, recorded as a pre-implementation workstation prerequisite). No Sharia/fiqh ruling or legal certification is issued.

## Findings

### IVSD-F001: Authentication authority selection must prevent shadow-credential bypasses and zero-provider lockouts without misrepresenting offline preparation as live IdP verification

When self-hosting administrators configure authentication for community platforms, two severe operational harms occur if configuration contracts are loose: (1) enabling Local Identity passwords alongside an enterprise Keycloak OIDC broker creates a shadow authentication backdoor that bypasses centralized MFA, conditional access, and user offboarding; and (2) allowing a configuration with no active authentication provider (such as `credentialAuthority: none` paired with `atproto.enabled: false`, or today's invalid `atproto` + `ATPROTO_LOGIN_ENABLED=false`) causes startup crashes or administrator lockout. At the same time, Configurator must never imply that choosing Keycloak or AT Protocol offline verifies realm connectivity, creates accounts, or grants host apply authority.

Under **Amanah (trustworthy custody)**, **Sidq (truthfulness)**, and **La Darar (non-harm)**, both Configurator's offline admission/validation layer and Event's `.NET 10` startup layer must independently enforce the exact five valid authentication topologies and disclose authority limits clearly.

- **Mechanism & Mitigation (`IVSD-M001`)**: Model Event's authentication contract orthogonally as `Authentication:CredentialAuthority` (`local | keycloak | none`, structurally making Local + Keycloak coexistence unrepresentable even in raw `.env`) plus `Authentication:Atproto:Enabled` (`true | false`), enforced at Event startup by `IValidateOptions<AuthenticationDeploymentOptions>` (rejecting `none` + `false`, rejecting `clientId == audience`, and rejecting bootstrap administrators targeting disabled providers) while preserving `MultiAuth` session continuity for active sessions during runtime switches. In Configurator, mirror the exact Two-Axis Option 1 UX (`ChoiceCards` for Credential Authority + `Switch` for AT Protocol), enforce the at-least-one invariant via `x-configurator.constraints`, and preserve truthful offline guidance stating that Configurator performs no live realm/PDS verification or apply actions.
- **Lifecycle / severity / claim type**: accepted / critical / security architecture and operator truthfulness constraint
- **Principles / domains**: Trust (Amanah), Truthfulness (Sidq), Non-Harm (La Darar) / authentication architecture, offline preparation boundaries
- **Stakeholders**: Community instance administrators, end-user attendees whose accounts depend on MFA/offboarding integrity, self-hosting operators
- **Controlled decision**: Two-Axis mutually exclusive Credential Authority (`local | keycloak | none`) + additive AT Protocol toggle across both Event startup validation and Configurator schema/UI
- **Evidence / validation**: `E01`, `E02`, `E03`, `E06`; inspected Event `AUTHENTICATION.md`, `AuthenticationProviderDeploymentOptions.cs`, `AuthProviderConfigurationService.cs`, `DynamicAuthSchemeManager.cs`, `KeycloakConnectionResolver.cs`, `ConfiguredAdministratorBootstrapProvider.cs`, and Configurator `examples/islamu-event/configurator.json`
- **Linked mitigation**: `IVSD-M001`
- **Owner / next validation**: Core, Event Auth, and Definition maintainers; Red invariant tests in Phases 1, 4, and 6 before implementation
- **Escalation**: None

### IVSD-F002: Declarative cross-field constraints and extended predicates must remain data-only, resource-bounded, and immune to secret-value probing

Introducing `x-configurator.constraints`, array-membership predicates (`contains`, `containsAny`, `containsAll`), numeric/reference comparisons (`gt`, `gte`, `lt`, `lte`, `equalsRef`, `notEqualsRef`, `ltRef`, `lteRef`), and conditional output bindings (`when`) into `Configurator.Core` carries two high-criticality security risks if loosely implemented: (1) an untrusted third-party definition could trigger CPU/memory exhaustion through deeply nested or quadratic constraint/reference evaluation in offline Browser WASM or CLI; and (2) evaluating a constraint whose condition reads a deferred or secret field could leak secret values into diagnostics or silently guess a branch when secret entry is denied or deferred.

Under **La Darar (non-harm)**, **Amanah (custody)**, and **Tajassus avoidance**, Configurator's evaluation kernel must stay strictly closed, bounded, and value-free.

- **Mechanism & Mitigation (`IVSD-M002`)**: Keep constraints strictly bound to the closed JSON predicate AST (zero expression strings, zero regexes, zero scripting), cap constraints at `<= 32` per object and `<= 256` per definition, and charge every constraint/predicate step against `CompositionBudget`. Enforce exact 3-valued logic (`true | false | null/unknown`) whenever a constraint or predicate reads an invalid, unobserved, or secret-deferred location—propagating `unknown` without guessing and never emitting raw supplied values, private map keys, or dynamic paths in `DefinitionDiagnostic`. Compute `relationship.constraints` (and corresponding predicate capabilities) automatically on admission so older consumers fail closed before collecting answers. Keep `DefinitionImport` strict and fail-closed on non-invertible conditional bindings.
- **Lifecycle / severity / claim type**: accepted / critical / DoS resilience, secret isolation, and fail-closed capability admission
- **Principles / domains**: Non-Harm (La Darar), Trust (Amanah), Privacy / Tajassus avoidance / Core admission, validation, import
- **Stakeholders**: Browser/Desktop/Terminal/CLI users opening third-party definitions, operators handling sensitive/secret workspaces
- **Controlled decision**: Closed AST `x-configurator.constraints`, `CompositionBudget` charging, 3-valued secret-deferred propagation, value-free `DefinitionDiagnostic` contract, computed capability admission
- **Evidence / validation**: `E01`, `E04`; inspected `DefinitionNodeReader.cs`, `DefinitionAdmission.cs`, `DefinitionValidator.cs`, `DefinitionValidationSession.cs`, `DefinitionDiagnostic.cs`, `DefinitionProfile.cs`, `DefinitionOutputLowering.cs`, `DefinitionImport.cs`
- **Linked mitigation**: `IVSD-M002`
- **Owner / next validation**: Core maintainers; Red adversarial budget-exhaustion, secret-probing, deferred-controller, and capability-rejection tests in Phase 1
- **Escalation**: Security review if arbitrary expression strings or regexes are ever proposed

### IVSD-F003: Sensitivity classification and cryptographic secret policies must protect real credentials without mislabeling public endpoints or inventing unsupported target keyring guarantees

In the current `islamu-event` definition, 19+ public connection identifiers (Keycloak endpoint/realm/client ID, S3 endpoint/bucket/region, SMTP host/port/username, PostgreSQL host/port/db/user, Cerbos gRPC endpoint, PostHog host) are mislabeled `sensitivity: "secret"`, desensitizing operators to real secret-consent prompts and hiding public hostnames behind password masks. Conversely, genuine cryptographic keys (`AUTHENTICATION_LOCAL_JWT_KEY`, admissions/promotions/setup HMAC keys, privacy erasure identity fence key) have no typed `symmetric-key` policy, while Event's ATProto JWKS/session keyrings use an Event-specific overlap-rotation schema (`status: "active" | "retired"`). Fabricating Event-specific keyring formats inside generic `Configurator.Core` would violate Core's vendor neutrality and risk generating keys that misrepresent rotation semantics.

Under **Amanah (custody)** and **Sidq (truthfulness)**, sensitivity floors must align accurately with real credential consumers, and cryptographic generation must match standard, verifiable algorithms without pretending to manage live key rotation.

- **Mechanism & Mitigation (`IVSD-M003`)**: Reclassify the 19+ verified public connection fields to `sensitivity: "public"` while keeping every real credential, private key, DSN/connection string, and API token at `sensitivity: "secret"` (verified against `provider-contract-inventory.md` and Event's `SecretDefinitionRegistry.cs`). Attach Core's existing `symmetric-key` (`HS256`, `base64`, `minBytes: 32`, `generation: { bytes: 64 }`) policy to Event's local JWT and HMAC/fence keys. Add vendor-neutral standard RFC 7517 `encoding: "jwks"` to `private-key` in `Configurator.Core` (reusing already-approved `Org.BouncyCastle` with `ZeroMemory` hygiene and zero new dependencies). In Event Phase 4, allow a standard single-key RFC 7517 `ES256` JWKS (omitting `status`) to default safely to `active` for clean first-run bootstrap while continuing to require explicit `status` (`active`/`retired`) whenever `keys.Length > 1` for overlap rotation; keep Event's custom symmetric session keyring as an explicit `existing` secret with clear operator guidance.
- **Lifecycle / severity / claim type**: accepted / high / credential custody accuracy and cryptographic honesty
- **Principles / domains**: Trust (Amanah), Truthfulness (Sidq), Clear Disclosure (Bayan) / secret cryptography, sensitivity policy
- **Stakeholders**: Self-hosting operators, security engineers managing key rotation, Browser users granting per-workspace secret consent
- **Controlled decision**: Accurate public vs. secret classification, standard RFC 7517 `jwks` in Core, single-key RFC 7517 acceptance + strict multi-key overlap validation in Event
- **Evidence / validation**: `E01`, `E02`, `E05`; inspected `SecretKeyMaterial.cs`, `SecretGenerator.cs`, `SecretValueValidator.cs`, `DefinitionSecretAdmission.cs`, Event `AtprotoClientKeyProvider.cs`, `AtprotoJwtService.cs`, `LocalIdentityOptions.cs`, `SecretDefinitionRegistry.cs`
- **Linked mitigation**: `IVSD-M003`
- **Owner / next validation**: Core, CLI, and Event maintainers; Red `SecretKeyMaterial` RFC 7517 JWKS mathematical/zeroing tests in Phase 2, Event overlap-rotation tests in Phase 4, and sensitivity audit tests in Phase 6
- **Escalation**: None

### IVSD-F004: Progressive disclosure, `ChoiceCards`/`CheckboxGroup` widgets, and multi-journey navigation must serve both English and Arabic community operators equitably and accessibly

Exposing 605 loosely gated settings in one 15-section wall—with 17 boolean flags disguised as string dropdowns, 25+ numeric bounds untyped as strings, and premature validation errors flashing on newly revealed panels—disproportionately burdens non-specialist mosque and community volunteers, keyboard/screen-reader users, and Arabic (`ar` RTL) operators. Poorly structured widgets or missing translations would exclude operators or drive unsafe copy-paste shortcuts.

Under **Adl (justice/equitable access)** and **Ihsan (craftsmanship in operator care)**, UI presentation upgrades must remain accessible, RTL-safe, keyboard-operable, and gracefully degradable across Browser, Desktop, Terminal, and CLI.

- **Mechanism & Mitigation (`IVSD-M004`)**: Implement `ChoiceCards` (accessible `role="radiogroup"` / keyboard arrow navigation, title + explanation + clear active state) and `CheckboxGroup` (accessible `fieldset`/`legend` checkboxes) in Browser and Desktop with neutral choice-list fallback in Terminal and zero semantic authority in widgets (layout never alters validation). Suppress eager "Required" error banners on freshly disclosed fields until touched or submission-checked while keeping all required/error obligations reachable in review and discovery. Restructure `islamu-event` revision 9 into three focused journeys (`quick-start`, `production-deployment`, `declarative-documents`), fix all 17 string-booleans to typed `boolean` switches and 25+ string-integers to bounded `integer` fields, provide full `ar` localization overrides for all new sections, groups, choices, and constraint messages, and verify zero `DefinitionQualityLinter` advisories.
- **Lifecycle / severity / claim type**: accepted / high / accessibility, RTL/Arabic equity, and operator comprehension
- **Principles / domains**: Justice (Adl), Excellence (Ihsan), Clear Disclosure (Bayan) / Presentation, Browser/Desktop/Terminal UX, localization
- **Stakeholders**: Community volunteers (English and Arabic), assistive-technology and keyboard-only operators, enterprise DevOps teams
- **Controlled decision**: Accessible `ChoiceCards` & `CheckboxGroup` widgets, multi-journey `islamu-event` IA, typed scalars, complete `ar` overrides, touched/submitted progressive-disclosure error timing
- **Evidence / validation**: `E01`, `E03`, `E06`; inspected `ConfigurationField.razor`, `FieldTemplates.axaml`, `DefinitionFieldPresentationMetadata.cs`, `DefinitionQualityLinter.cs`, `examples/islamu-event/configurator.json`
- **Linked mitigation**: `IVSD-M004`
- **Owner / next validation**: Presentation, Browser, Desktop, Terminal, and Definition maintainers; bUnit accessibility/RTL tests and Desktop/Terminal tests in Phase 3, `definition lint --quality` zero-advisory gate in Phase 6
- **Escalation**: Manual screen-reader assistive-technology verification remains separately tracked under qualification limits (never claimed by automated bUnit/headless checks alone)

### IVSD-F005: Canonical identity immutability, MIT/clean-room provenance, and cross-repo authority separation must be preserved across both repositories

Because Option A modifies both Configurator (MIT) and Event (independent repository and runtime authority), careless coupling could mutate historical `store/islamu-event/releases/1..8.json` digests, introduce build dependencies from Configurator onto Event, leak Event test/signing authority into Configurator, or import third-party schema libraries without license closure.

Under **Haqq al-'Ibad (rights of others)** and **Amanah**, repository boundaries, immutable canonical history, and clean-room zero-dependency provenance must remain intact.

- **Mechanism & Mitigation (`IVSD-M005`)**: Implement all Configurator Core/client changes clean-room in C# with **zero new NuGet packages** (reusing existing `Org.BouncyCastle` and `MudBlazor`/`Avalonia`/`Terminal.Gui`). Preserve `store/islamu-event/releases/1.json..8.json` byte-identical and publish `islamu-event` `revision: 9` as an append-only release (`releases/9.json`) with exact canonical SHA-256 parity between Event's `configurator/definitions/islamu-event/definition.json` and Configurator's `examples/islamu-event/definition.json`. Keep zero build/assembly reference from Configurator to Event, and enforce ongoing parity from the **Event** side via `ConfiguratorEnvironmentParityTests` in `tests/Event.Architecture.Tests/` with an explicit reviewed exclusion allowlist (excluding `ISLAMU_TEST_*`, retired keys, and external signers).
- **Lifecycle / severity / claim type**: accepted / high / IP provenance, immutable identity, and repository authority boundary
- **Principles / domains**: Rights of Others (Haqq al-'Ibad), Trust (Amanah) / IP governance, Store integrity, architecture boundaries
- **Stakeholders**: Upstream open-source authors, MIT consumers of Configurator, operators pinned to revisions `1..8`, Event maintainers
- **Controlled decision**: Zero new dependencies, append-only Store revision 9, Event-owned parity test, zero Configurator-to-Event build coupling
- **Evidence / validation**: `E01`, `E02`, `E04`; inspected `AGENTS.md`, `PROJECTS.md`, `store/islamu-event/releases/`, `Event/tests/Event.Architecture.Tests/ConfiguratorDefinitionArchitectureTests.cs`
- **Linked mitigation**: `IVSD-M005`
- **Owner / next validation**: All phase owners; `Configurator.Architecture.Tests`, `BuildDefinitionStore.cs`, `.ci/scripts/validate-dependency-license-policy.cs`, and Event `ConfiguratorEnvironmentParityTests` in Phase 6
- **Escalation**: Legal/IP escalation only if any third-party package or external copyrighted schema text is ever proposed

## Common Overlooked Failures And Outcomes

1. **Non-Invertible Projections Breaking Strict Existing-File Import:** Adding conditional output mappings for auth keys when Event kept `AUTHENTICATION_PROVIDER=atproto` + `ATPROTO_LOGIN_ENABLED=true` would break Configurator's strict one-to-one inverse import (`DefinitionImport`). Moving Event to orthogonal `AUTHENTICATION_CREDENTIAL_AUTHORITY` + `AUTHENTICATION_ATPROTO_ENABLED` preserves exact 1:1 unconditional bindings and lossless strict import.
2. **Ghost-State Validation Failures on Provider Switching:** Switching `credentialAuthority` from `keycloak` to `local` while retaining previously entered Keycloak values in workspace memory must not leak Keycloak keys into `.env` output or fire `keycloak-client-not-audience` constraints while Keycloak is inactive. Constraints whose referenced subtree is inactive must evaluate strictly over the active effective tree (or declare an applicability guard).
3. **Forgetting `DefinitionPredicateLowering` for New Predicate Positions:** `DefinitionPredicateLowering.Schema` currently lowers `applicableWhen` and `suggestedFrom.when`, omitting `requiredWhen`. Extending it to lower `requiredWhen`, `constraints[*].assert`, and `outputs[*].bindings[*].when` prevents named predicates from failing runtime admission.
4. **Silently Breaking Historical Store Digests:** Editing `store/islamu-event/releases/1..8.json` or reusing `revision: 8` with changed bytes would violate `DefinitionRegistry` immutability and break pinned browser launch URLs. Always increment to `revision: 9` via native revision tooling.

## Recommendations

1. **Adopt Two-Axis Orthogonal Auth (`AUTHENTICATION_CREDENTIAL_AUTHORITY` + `AUTHENTICATION_ATPROTO_ENABLED`) in Event and Two-Axis Cards + Switch (Option 1) in Configurator.** Structurally eliminates Local + Keycloak coexistence at both UI and `.env` layers, matches Event's Blazor onboarding UX, and preserves 1:1 strict inverse import.
2. **Adopt Closed Predicate-AST `x-configurator.constraints` + Bounded Operators + `ChoiceCards`/`CheckboxGroup` + Standard RFC 7517 `jwks` in `Configurator.Core`.** Gives Configurator enterprise-grade cross-field validation and modern UI affordances with zero new NuGet packages and zero Turing-complete scripting risks.
3. **Overhaul `islamu-event` to Revision 9 Across All Domains and Add an Event CI Parity Test.** Fixes all 605-field progressive-disclosure, typing, sensitivity, and secret-policy gaps in one clean development-baseline revision and prevents future 92-key drift automatically.

### Rejected Alternatives
- **Allowing Local Identity + Keycloak simultaneously for new logins:** Rejected — creates a shadow-password security bypass around Keycloak MFA/offboarding and conflicts with Event's `IdentityCorrelationPolicy`.
- **Embedding a general CEL / JavaScript / full JSON Schema `allOf`/`not` engine in `Configurator.Core`:** Rejected — violates `ADR-definition-standard-v2.md` D01/D12, adds Browser WASM payload and DoS/license closure risk, and fragments the single Core evaluator.
- **Adding Event-specific `"status": "active" | "retired"` keyring semantics into generic `Configurator.Core`:** Rejected — violates `AGENTS.md` Rule 1 (Independent Runtime); standard RFC 7517 `jwks` stays vendor-neutral in Core while Event owns single-key default + multi-key overlap validation.
- **Keeping backward-compatibility env var aliases (`AUTHENTICATION_PROVIDER`, `KEYCLOAK_BLAZOR_CLIENT_ID`, `GOOGLE_CLIENT_*`) in Event:** Rejected — explicitly in pre-release development mode where breaking changes that eliminate illegal states and key duplication are first-class.

## Stakeholders

| Stakeholder | Interest / Vulnerability | Impact of Planned Change |
|---|---|---|
| Mosque / Community Self-Hosting Volunteers | Low DevOps bandwidth; high risk of misconfiguration or accidental lockout | `quick-start` journey, Two-Axis Auth Cards, typed switches/ints, and local `HS256`/`ES256` generation remove guesswork and prevent invalid startup states. |
| Enterprise / Multi-Tenant Operators | Strict MFA, offboarding, least-privilege DB roles, Infisical, Cerbos, and zero drift | `production-deployment` journey exposes full Event parity (including specialized DB roles, host authority, Cerbos publication) without cluttering basic setups. |
| Event End Users (Attendees & Organizers) | Account security, privacy, and reliable access | Eliminating shadow local credentials alongside Keycloak and enforcing typed cryptographic strength strengthens account custody. |
| Arabic & Assistive-Technology Operators | Equitable RTL comprehension and keyboard/screen-reader operability | Full `ar` localization overrides, accessible `ChoiceCards`/`CheckboxGroup`, and neutral Terminal fallback preserve parity. |
| Third-Party Configurator Adopters & MIT Recipients | Vendor-neutral, offline-safe, clean-room MIT engine | Zero Event leakage into Core, zero new dependencies, immutable Store history `releases/1..8.json`. |

## I-VSD Principles And Domains

- **Amanah (Trustworthy Custody):** Secret sensitivity accuracy (`IVSD-F003`), value-free constraint diagnostics (`IVSD-F002`), fail-closed authentication invariants (`IVSD-F001`), immutable canonical identity (`IVSD-F005`).
- **Sidq (Truthfulness) & Bayan (Clear Disclosure):** Honest offline-preparation vs. live-IdP boundaries (`IVSD-F001`), accurate public vs. secret labeling (`IVSD-F003`), clear human-readable constraint error guidance (`IVSD-F004`).
- **La Darar (Non-Harm):** Budget-charged non-executable AST constraints (`IVSD-F002`), eliminating startup-crashing auth combinations and shadow password bypasses (`IVSD-F001`).
- **Adl (Justice) & Ihsan (Excellence):** Accessible `ChoiceCards`/`CheckboxGroup`, full Arabic RTL parity, and multi-journey cognitive-load reduction (`IVSD-F004`).
- **Haqq al-'Ibad (Rights of Others):** Clean-room first-party implementation with zero new dependencies and preserved Store history (`IVSD-F005`).

## Validation Gaps

1. **Workstation SDK prerequisite:** Both repositories pin `.NET SDK 10.0.404` (`rollForward: disable`) in `global.json`, while `/usr/share/dotnet/sdk` currently has `11.0.100`; no build or test ran during planning.
2. **Human assistive-technology & published-host qualification:** Automated bUnit, Avalonia headless, and Terminal tests verify ARIA semantics and keyboard handling, but real screen-reader verification and published Browser AOT / Desktop X11 / real Event container startup remain separate qualification evidence.
3. **Arabic linguistic review:** Planned `ar` translations require native-speaker review beyond automated coverage checks.

## Escalation Needed

- **Before planning approval:** None (user explicitly approved Option A cross-repo redesign and Option 1 Two-Axis Auth Cards + Switch UX).
- **Before implementation:** Restore `.NET SDK 10.0.404` (or confirm authorized SDK resolution) and coordinate clean staging around existing unrelated working-tree modifications in Configurator (`Configurator.Desktop`/`Presentation`) and Event (`.agents/`/`docs/`).
- **Before release:** Published Browser AOT / Desktop NativeHost qualification and live Event Compose/Standalone smoke testing remain separate release gates; no scholarly/fiqh escalation is triggered because this workstream concerns configuration mechanics and security invariants rather than religious-legal rulings.

## Evidence Reviewed

- `E01` — Configurator core & authoring sources: `AGENTS.md`, `PROJECTS.md`, `docs/internal/QUICK_REFERENCE.md`, `docs/internal/CORE_DEFINITION_CONTRACT.md`, `docs/internal/adr/ADR-definition-standard-v2.md`, `docs/public/definition-standard.md`, `docs/public/definition-reference.md`, `dev/backlog/definition-profile-advanced-assertions.md`, `src/Configurator.Core/Definitions/{DefinitionProfile,DefinitionNodeReader,DefinitionAdmission,DefinitionValidator,DefinitionValidationSession,DefinitionDiagnostic,DefinitionFieldWidget,DefinitionFieldPresentationMetadata,DefinitionSecretVocabulary,DefinitionSecretAdmission}.cs`, `src/Configurator.Core/Definitions/Authoring/{DefinitionOutputLowering,DefinitionPredicateLowering,DefinitionQualityLinter}.cs`, `src/Configurator.Core/Secrets/{SecretGenerator,SecretKeyMaterial,SecretValueValidator}.cs`, `src/Configurator.Presentation/Form/DefinitionFieldValidation.cs`, `src/Configurator.Browser/Components/Configuration/{ConfigurationField.razor,ConfigurationDiagnosticText.cs}`, `eng/configurator/Configurator.DefinitionSchemaGenerator/Program.cs`.
- `E02` — Event runtime & architecture sources: `Event/docs/internal/{AUTHENTICATION.md,CONFIGURATION.md}`, `Event/dev/zarchive/aspnet-identity-auth/aspnet-identity-auth-cto-review.md`, `Event/.env.example`, `Event/docker-compose.yml`, `Event/src/Explore.AppHost/AppHost.cs`, `Event/src/Explore.Application/Configuration/{AuthenticationProviderDeploymentOptions,LocalIdentityOptions}.cs`, `Event/src/Explore.Application/Services/AuthProviderConfigurationService.cs`, `Event/src/Explore.Application/DTOs/Onboarding/Validators/AuthProviderConfigurationDtoValidator.cs`, `Event/src/Explore.Application/Features/InstanceOnboarding/Services/{AuthenticationProviderLockoutPolicy,KeycloakConnectionResolver}.cs`, `Event/src/Explore.Infrastructure/Authentication/RuntimeAuthenticationProviderDispatcher.cs`, `Event/src/Explore.Infrastructure/Services/ConfiguredAdministratorBootstrapProvider.cs`, `Event/src/Explore.API/Extensions/{AuthenticationExtensions,ConfigurationExtensions}.cs`, `Event/src/Explore.API/Authentication/{AtprotoJwtOptions,AtprotoJwtService}.cs`, `Event/src/Explore.Blazor/Services/{DynamicAuthSchemeManager,Auth/AtprotoClientKeyProvider}.cs`, `Event/src/Explore.Blazor/Extensions/ConfigurationExtension.cs`, `Event/src/Explore.Blazor.Client/Pages/{Admin/Instance/Components/InstanceAuthProviderSection.razor,Onboarding/AuthProviderConfiguration.razor}`, `Event/src/Explore.Domain/Settings/Definitions/AuthenticationSettingDefinitions.cs`, `Event/tests/Event.Wire.Contracts.UnitTests/ConfigurationPortability/ConfiguratorDefinitionArtifactTests.cs`, `Event/tests/Event.Architecture.Tests/ConfiguratorDefinitionArchitectureTests.cs`.
- `E03` — Maintained `islamu-event` definition & inventory: `Configurator/examples/islamu-event/{configurator.json,definition.json,provider-contract-inventory.md}`, `Event/configurator/definitions/islamu-event/{configurator.yaml,definition.json}` (verified byte-identical revision 8, digest `1c5c02326014708b23053526ce7e7d4402539fad983d4e16b9539d247ea2e286`), `Configurator/store/islamu-event/releases/1..8.json`, `Event/tests/Event.Wire.Contracts.UnitTests/Fixtures/Configurator/islamu-event/environment-catalogue.json`.
- `E04` — Governance & release contracts: `Configurator/.agents/contract/intents.yaml`, `Configurator/eng/release/policy/scope-registry.yaml`, `Event/eng/release/policy/scope-registry.yaml`, `Configurator/global.json`, `Event/global.json`.
- `E05` — Cryptographic & secret boundaries: `SecretKeyMaterial.cs` (`Org.BouncyCastle`), `AtprotoClientKeyProvider.cs`, `SecretDefinitionRegistry.cs`, `SecretStartupConfigurationProjection.cs`.
- `E06` — Neutral industry specification research (2026-12-01): JSON Schema Draft 2020-12 conditional validation, Kubernetes CRD `x-kubernetes-validations` declarative cross-field invariants, enterprise multi-IdP primary-authority + OIDC brokering best practices, and schema-driven progressive disclosure UX patterns.

## Missing Evidence

- No compiled builds, MTP test runs, Playwright browser qualification, Desktop NativeHost X11 checks, or live Event container startups were executed during planning.
- Exact Event `ATPROTO_SESSION_ENCRYPTION_KEYRING` parser format was not fully unpacked beyond `SecretDefinitionRegistry` (`OverlapRollout`); Phase 4 verifies whether it stays manual `existing` or warrants a separate follow-up.
- Exact Event consumer mapping for every one of the 92 catalogue delta variables (especially host-topology fields like `EFFECTIVEHOSTAUTHORITY__*` and specialized DB roles in Compose vs direct process) will be verified against Event's live binders during Phases 4–6 before emitting them into revision 9.

## Context Inventory

- Active Configurator workspace: `/home/amir/ISLAMU/Github/Configurator` (branch `main`, unrelated modified Desktop/Presentation files preserved untouched).
- Companion Event repository: `/home/amir/ISLAMU/Github/Event` (branch `develop`, unrelated modified `.agents/`/`docs/` files preserved untouched).
- Configurator `dev/active/` was empty before creating `dev/active/event-configuration-and-schema-redesign/`.

## Planning Handoff
- Workstream: event-configuration-and-schema-redesign
- Status: current
- Reviewed input: `dev/active/event-configuration-and-schema-redesign/event-configuration-and-schema-redesign-plan.md` (revision 1)
- Findings and mitigations: `IVSD-F001` -> `IVSD-M001`, `IVSD-F002` -> `IVSD-M002`, `IVSD-F003` -> `IVSD-M003`, `IVSD-F004` -> `IVSD-M004`, `IVSD-F005` -> `IVSD-M005`
- Required plan mappings: `IVSD-F001/M001` -> Scenarios 3.1, 3.5 & Tasks 1.1, 4.1–4.3, 6.1; `IVSD-F002/M002` -> Scenarios 3.1, 3.2, 3.4 & Tasks 1.1–1.5; `IVSD-F003/M003` -> Scenarios 3.3, 3.5, 3.6 & Tasks 2.1–2.3, 4.3, 6.1; `IVSD-F004/M004` -> Scenarios 3.3, 3.6 & Tasks 2.4, 3.1–3.5, 5.1, 6.1–6.2; `IVSD-F005/M005` -> Scenarios 3.4, 3.6 & Tasks 2.1, 6.2–6.4
- Escalations required before: implementation (restore `.NET SDK 10.0.404` and isolate staging from unrelated dirty files); release (published browser/desktop qualification & live Event runtime smoke tests)
- Refresh triggers: Any change to Event's authentication mutual-exclusivity rules, Configurator's data-only/no-regex boundary, secret sensitivity policy, Store release immutability, third-party dependencies, or cross-repo ownership boundaries.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-01 | none | draft | Initial integrated planning intake for `event-configuration-and-schema-redesign` | Shared cross-repo evidence packet (`E01`–`E06`) |
| 2026-12-01 | draft | current | Revalidated against completed `event-configuration-and-schema-redesign` plan/context/tasks triad revision 1; all `IVSD-F001..F005` / `IVSD-M001..M005` mapped to scenarios and tasks | `event-configuration-and-schema-redesign-{plan,context,tasks}.md` (`plan-aligned`) |
