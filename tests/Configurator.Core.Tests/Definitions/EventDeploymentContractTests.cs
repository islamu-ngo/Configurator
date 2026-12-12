using System.Text;
using System.Text.Json;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;
using Configurator.Core.Secrets;

namespace Configurator.Core.Tests.Definitions;

internal sealed class EventDeploymentContractTests
{
    [Test]
    public async Task FreshEnvironmentStartsWithStandaloneAndAllComponents()
    {
        DefinitionValidationResult validation = DefinitionValidator.Validate(Definition().Preparation, new AnswerSnapshot(0, new Dictionary<string, JsonElement>()));
        await Assert.That(validation.TryGetEffectiveValue(DefinitionPath.Parse("/deployment/recipe"), out JsonElement recipe)).IsTrue();
        await Assert.That(recipe.GetString()).IsEqualTo("standalone");
        await Assert.That(validation.TryGetEffectiveValue(DefinitionPath.Parse("/deployment/scope"), out JsonElement scope)).IsTrue();
        await Assert.That(scope.GetString()).IsEqualTo("all");
    }

    [Test]
    public async Task BlazorScopeExcludesApiAdministratorAndRequiresItsExternalApiConnection()
    {
        Definition definition = Definition();
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, DefinitionPathLookup.Answers(0,
            ("/deployment/recipe", "separate-images"), ("/deployment/scope", "blazor"),
            ("/platform/setupSecret", "synthetic-api-administrator-sentinel"), ("/apiEndpoint", "https://api.example.test/")));
        await Assert.That(validation.Node(definition, "/platform/setupSecret").IsActive).IsFalse();
        await Assert.That(validation.Node(definition, "/apiEndpoint").IsRequired).IsTrue();
        await Assert.That(validation.TryGetEffectiveValue(DefinitionPath.Parse("/platform/setupSecret"), out _)).IsFalse();
    }

    [Test]
    public async Task SecretAuthoritySelectionIsRequiredWithoutAnOptionalSecurityToggle()
    {
        Definition definition = Definition();
        DefinitionValidationResult validation = DefinitionValidator.Validate(definition.Preparation, new AnswerSnapshot(0, new Dictionary<string, JsonElement>()));
        DefinitionNodeState authority = validation.Node(definition, "/secrets/provider");
        await Assert.That(authority.IsActive).IsTrue();
        await Assert.That(authority.IsRequired).IsTrue();
    }

    [Test]
    public async Task CombinedAdminOriginReachesRoutingAndApiConsumersFromOneAnswer()
    {
        AnswerSnapshot source = AnswerSnapshotCodec.ParseJson(Resource("EventAnswers.environment-standalone.json"), 6);
        var values = source.Values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        values.Set("/instanceAdminPublicOrigin", "https://admin.example.test/");
        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(Definition().Preparation, "environment-standalone", new AnswerSnapshot(7, values));
        await Assert.That(result.Succeeded).IsTrue();
        using DefinitionArtifact artifact = result.Artifact!;
        string text = Encoding.UTF8.GetString(artifact.Bytes.Span);
        await Assert.That(text).Contains("INSTANCE_ADMIN_PUBLIC_ORIGIN=https://admin.example.test/\n");
        await Assert.That(text).Contains("Bff__AdminHosts__0=https://admin.example.test/\n");
    }

    [Test]
    public async Task BlazorCompleteAndDraftBytesExcludeRetainedApiAndMigrationAuthority()
    {
        AnswerSnapshot source = AnswerSnapshotCodec.ParseJson(Resource("EventAnswers.environment-blazor.json"), 4);
        var values = source.Values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        // Values retained from an API-scope session stay in scope-excluded members of included groups.
        values.Set("/platform/setupSecret", "synthetic-api-administrator-sentinel");
        values.Set("/recipientAuthorities/infisical/migration/clientSecret", "synthetic-migration-sentinel");
        values.Set("/recipientAuthorities/infisical/api/clientSecret", "synthetic-api-vault-sentinel");
        values.Set("/hosting/replicaCount", 2);
        var answers = new AnswerSnapshot(5, values);
        Definition definition = Definition();
        DefinitionArtifactResult complete = DefinitionArtifactComposer.Compose(definition.Preparation, "environment-blazor", answers);
        await Assert.That(complete.Succeeded).IsTrue();
        using DefinitionArtifact artifact = complete.Artifact!;
        string completeText = Encoding.UTF8.GetString(artifact.Bytes.Span);
        await Assert.That(completeText).DoesNotContain("synthetic-api-");
        await Assert.That(completeText).DoesNotContain("synthetic-migration-");
        DefinitionDraftArtifactResult draft = DefinitionDraftArtifactComposer.Compose(definition.Preparation, "environment-blazor", answers);
        await Assert.That(draft.Succeeded).IsTrue();
        using DefinitionArtifact draftArtifact = draft.Artifact!;
        string draftText = Encoding.UTF8.GetString(draftArtifact.Bytes.Span);
        await Assert.That(draftText).DoesNotContain("synthetic-api-");
        await Assert.That(draftText).DoesNotContain("synthetic-migration-");
        await Assert.That(DefinitionArtifactComposer.Compose(definition.Preparation, "environment-api", answers).Succeeded).IsFalse();
    }

    [Test]
    [Arguments("environment-api", "separate-images", "api", true)]
    [Arguments("environment-standalone", "standalone", "all", true)]
    [Arguments("environment-blazor", "separate-images", "blazor", false)]
    public async Task RetirementCredentialAnswersArePreparedOnlyForOwningProcess(
        string artifactId, string recipe, string scope, bool receivesCredentials)
    {
        AnswerSnapshot source = AnswerSnapshotCodec.ParseJson(Resource($"EventAnswers.{artifactId}.json"), 0);
        var values = source.Values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        values.Set("/deployment/recipe", recipe);
        values.Set("/deployment/scope", scope);
        values.Set("/database/provider", "PostgreSql");
        values.Set("/database/host", "database.example.test");
        values.Set("/database/name", "synthetic_event");
        values.Set("/database/migratorUsername", "synthetic_migration");
        values.Set("/database/migratorPassword", "synthetic-migrator-password-not-for-use");
        values.Set("/database/runtimeUsername", "synthetic_runtime");
        values.Set("/database/runtimePassword", "synthetic-runtime-password-not-for-use");
        values.Set("/database/postgresRoles/tenantRetirementUsername", "synthetic_retirement_login");
        values.Set("/database/postgresRoles/tenantRetirementPassword", "synthetic-retirement-canary");
        Definition definition = Definition();

        DefinitionArtifactResult result = DefinitionArtifactComposer.Compose(definition.Preparation, artifactId, new AnswerSnapshot(1, values));
        await Assert.That(result.Succeeded).IsTrue();
        using DefinitionArtifact artifact = result.Artifact!;
        string text = Encoding.UTF8.GetString(artifact.Bytes.Span);
        if (receivesCredentials)
        {
            await Assert.That(text).Contains("DATABASE_TENANT_RETIREMENT_USERNAME=synthetic_retirement_login\n");
            await Assert.That(text).Contains("DATABASE_TENANT_RETIREMENT_PASSWORD=synthetic-retirement-canary\n");
        }
        else
        {
            await Assert.That(text).DoesNotContain("DATABASE_TENANT_RETIREMENT_");
            await Assert.That(text).DoesNotContain("synthetic-retirement-canary");
            await Assert.That(text).DoesNotContain("synthetic_retirement_login");
        }
    }

    [Test]
    public async Task EventDefinitionPassesExpandedQualityLintWithArabicGuidance()
    {
        Definition definition = Definition();
        IReadOnlyList<DefinitionQualityAdvisory> advisories = DefinitionQualityLinter.Lint(definition.Preparation);
        await Assert.That(advisories).IsEmpty();

        var localization = definition.Preparation.Localization;
        await Assert.That(localization.Locales).Contains("en");
        await Assert.That(localization.Locales).Contains("ar");

        string[] checkedPointers =
        [
            "/configuration/properties/bootstrapAdministrator/properties/firstName/description",
            "/configuration/properties/database/properties/host/description",
            "/configuration/properties/hosting/properties/replicaCount/description",
            "/configuration/properties/deployment/properties/recipe/x-configurator/choices/0/explanation",
            "/configuration/properties/deployment/properties/scope/x-configurator/choices/0/explanation",
            "/configuration/properties/operation/x-configurator/choices/0/explanation"
        ];
        foreach (string pointer in checkedPointers)
        {
            string? arabic = localization.Text(locale: "ar", schemaPath: pointer, baseText: null);
            await Assert.That(arabic).IsNotNull().Because(pointer);
            await Assert.That(string.IsNullOrWhiteSpace(arabic)).IsFalse().Because(pointer);
        }
    }

    [Test]
    public async Task EventSecretPoliciesSeparateFirstPartyLocalGenerationFromThirdPartyExistingCredentials()
    {
        Definition definition = Definition();

        string[] firstPartyLocalSecrets =
        [
            "/platform/setupSecret",
            "/localBootstrap/password",
            "/database/migratorPassword",
            "/database/runtimePassword",
            "/database/erasure/migratorPassword",
            "/database/erasure/runtimePassword",
            "/postgresql/password",
            "/identity/database/migratorPassword",
            "/identity/database/runtimePassword",
            "/cerbos/adminPassword",
            "/recipientAuthorities/bffSession/redisPassword",
            "/supportingServices/cerbos/postgresPassword",
            "/supportingServices/coop/databasePassword",
            "/supportingServices/coop/scyllaPassword",
            "/supportingServices/formbricks/databasePassword",
            "/supportingServices/keycloak/adminPassword",
            "/supportingServices/keycloak/dbPassword",
            "/supportingServices/svix/dbPassword",
            "/supportingServices/weblate/adminPassword",
            "/supportingServices/weblate/postgresPassword"
        ];

        foreach (string pointer in firstPartyLocalSecrets)
        {
            DefinitionNode node = definition.Field(pointer).Node;
            DefinitionSecretSpecification? policy = node.Secret;
            await Assert.That(policy).IsNotNull().Because(pointer);
            await Assert.That(policy!.Acquisition).IsEqualTo(DefinitionSecretAcquisition.Local).Because(pointer);
            await Assert.That(policy.Generation).IsNotNull().Because(pointer);
            using SecretGenerationResult generated = SecretGenerator.Generate(policy);
            await Assert.That(generated.Succeeded).IsTrue().Because(pointer);
            await Assert.That(SecretValueValidator.Validate(policy, generated.Output!.CopyValue())).IsEmpty().Because(pointer);
        }

        string[] thirdPartyExistingSecrets =
        [
            "/keycloak/blazorClientSecret",
            "/payments/stripe/platformSecretKey",
            "/payments/stripe/webhookSecret",
            "/svix/authToken",
            "/svix/operationalWebhookSecret",
            "/recipientAuthorities/infisical/api/clientSecret",
            "/recipientAuthorities/infisical/bff/clientSecret",
            "/recipientAuthorities/infisical/migration/clientSecret",
            "/s3Storage/secretAccessKey",
            "/messaging/smtp/password",
            "/integrations/ai/anthropicApiKey",
            "/integrations/ai/openaiApiKey"
        ];

        foreach (string pointer in thirdPartyExistingSecrets)
        {
            DefinitionNode node = definition.Field(pointer).Node;
            DefinitionSecretSpecification? policy = node.Secret;
            await Assert.That(policy).IsNotNull().Because(pointer);
            await Assert.That(policy!.Acquisition).IsEqualTo(DefinitionSecretAcquisition.Existing).Because(pointer);
            await Assert.That(policy.Generation).IsNull().Because(pointer);
            bool hasDescription = node.Keywords.TryGetProperty("description", out JsonElement desc)
                && desc.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(desc.GetString());
            bool hasInstructions = node.Keywords.TryGetProperty("x-configurator", out JsonElement ext)
                && ext.ValueKind == JsonValueKind.Object
                && ext.TryGetProperty("guidance", out JsonElement guidance)
                && guidance.ValueKind == JsonValueKind.Object
                && guidance.TryGetProperty("instructions", out JsonElement instructions)
                && instructions.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(instructions.GetString());
            await Assert.That(hasDescription || hasInstructions).IsTrue().Because(pointer);
        }
    }

    private static byte[] Resource(string name)
    {
        using Stream stream = typeof(EventDeploymentContractTests).Assembly.GetManifestResourceStream(name)!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Definition Definition()
    {
        return DefinitionCodec.ParseJson(Resource("EventDefinition"));
    }
}
