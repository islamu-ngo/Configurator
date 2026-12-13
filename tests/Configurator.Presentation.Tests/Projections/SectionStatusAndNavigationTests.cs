namespace Configurator.Presentation.Tests;

using System.Text;
using Configurator.Core.Definitions;

internal sealed partial class SectionStatusAndNavigationTests
{
    [Test]
    public async Task ScalarRenderEpochsSeparateLocalEditsFromWorkspaceDisclosureChanges()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation);
        long optional = form.GetSectionScalarEpoch("optional-sec");
        long identity = form.GetSectionScalarEpoch("identity-sec");
        long issuer = form.GetRootScalarEpoch("extraIssuer");

        await Assert.That(form.EditValue(["optionalPort"], "8080")).IsTrue();
        await Assert.That(form.GetSectionScalarEpoch("optional-sec") > optional).IsTrue();
        await Assert.That(form.GetSectionScalarEpoch("identity-sec")).IsEqualTo(identity);
        await Assert.That(form.GetRootScalarEpoch("extraIssuer")).IsEqualTo(issuer);

        form.SetDisclosureOverride(FieldDisclosure.Advanced);
        await Assert.That(form.GetSectionScalarEpoch("identity-sec") > identity).IsTrue();
        await Assert.That(form.GetRootScalarEpoch("extraIssuer") > issuer).IsTrue();
    }

    [Test]
    public async Task MultiSegmentPointersSeparateNestedSectionOwnershipWithoutDoubleCounting()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);

        await Assert.That(form.Projection.SectionStatuses["db-conn"].Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.SectionStatuses["db-conn"].Progress.Missing).IsEqualTo(1);
        await Assert.That(form.Projection.SectionStatuses["db-sec"].Progress.Required).IsEqualTo(1);
        await Assert.That(form.Projection.SectionStatuses["db-sec"].Progress.Missing).IsEqualTo(1);
        await Assert.That(form.Projection.SectionStatuses["db-sec"].ConfigurationStatus)
            .IsEqualTo(SectionConfigurationStatus.SecretDeferred);
        await Assert.That(form.Projection.SectionStatuses["db-conn"].ConfigurationStatus)
            .IsEqualTo(SectionConfigurationStatus.MissingRequired);

        // Editing only /database/host completes db-conn without marking db-sec complete or double-counting.
        form.EditValue(DefinitionPath.FromSegments(["database", "host"]), "db.local");

        await Assert.That(form.Projection.SectionStatuses["db-conn"].ConfigurationStatus)
            .IsEqualTo(SectionConfigurationStatus.RequiredComplete);
        await Assert.That(form.Projection.SectionStatuses["db-conn"].Progress.Ready).IsEqualTo(1);
        await Assert.That(form.Projection.SectionStatuses["db-sec"].ConfigurationStatus)
            .IsEqualTo(SectionConfigurationStatus.SecretDeferred);
    }

    [Test]
    public async Task SectionStatusPrioritizesInvalidOptionalOverOptionalUnsetAndSeparatesCoverage()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation);

        SectionStatusProjection optStatus = form.Projection.SectionStatuses["optional-sec"];
        await Assert.That(optStatus.ConfigurationStatus).IsEqualTo(SectionConfigurationStatus.OptionalUnset);
        await Assert.That(optStatus.Coverage).IsEqualTo(SectionReviewCoverage.NotVisited);

        // Invalid optional draft immediately elevates status to Invalid without altering review coverage.
        form.EditValue(["optionalPort"], "not-an-integer");
        await Assert.That(form.Projection.SectionStatuses["optional-sec"].ConfigurationStatus)
            .IsEqualTo(SectionConfigurationStatus.Invalid);
        await Assert.That(form.Projection.SectionStatuses["optional-sec"].Coverage)
            .IsEqualTo(SectionReviewCoverage.NotVisited);

        long baselineRevision = form.InputRevision;
        int viewNotifications = 0;
        form.ViewChanged += (_, _) => viewNotifications++;

        await Assert.That(form.RecordSectionOpened("optional-sec")).IsTrue();
        await Assert.That(form.Projection.SectionStatuses["optional-sec"].Coverage)
            .IsEqualTo(SectionReviewCoverage.Opened);
        await Assert.That(form.InputRevision).IsEqualTo(baselineRevision);
        await Assert.That(viewNotifications).IsEqualTo(1);

        await Assert.That(form.SetSectionReviewed("optional-sec")).IsTrue();
        await Assert.That(form.Projection.SectionStatuses["optional-sec"].Coverage)
            .IsEqualTo(SectionReviewCoverage.Reviewed);
        await Assert.That(form.InputRevision).IsEqualTo(baselineRevision);
        await Assert.That(viewNotifications).IsEqualTo(2);

        // Exposing a newly active field inside reviewed section downgrades Reviewed -> Opened + flags NewlyRelevant.
        form.EditValue(["enableExtraIdentity"], "true");
        SectionStatusProjection downgraded = form.Projection.SectionStatuses["identity-sec"];
        // Before identity-sec is reviewed, it stays NotVisited; test review then newly relevant in identity-sec:
        form.EditValue(["enableExtraIdentity"], "false");
        form.SetSectionReviewed("identity-sec");
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].Coverage)
            .IsEqualTo(SectionReviewCoverage.Reviewed);
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].HasNewlyRelevantSettings).IsFalse();

        form.EditValue(["enableExtraIdentity"], "true");
        downgraded = form.Projection.SectionStatuses["identity-sec"];
        await Assert.That(downgraded.Coverage).IsEqualTo(SectionReviewCoverage.Opened);
        await Assert.That(downgraded.HasNewlyRelevantSettings).IsTrue();
    }

    [Test]
    public async Task HiddenOptionalFieldsAndDualDenominatorsUpdateWithoutAdvancingInputRevision()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation);
        form.SetDisclosureOverride(FieldDisclosure.Essential);

        SectionStatusProjection optStatus = form.Projection.SectionStatuses["optional-sec"];
        await Assert.That(optStatus.AvailableOptionalCount).IsGreaterThan(0);
        await Assert.That(optStatus.HiddenOptionalTitles.Contains("Optional Port")).IsTrue();

        WorkspaceProgressSummary summary = form.Projection.ProgressSummary;
        await Assert.That(summary.TotalRequired).IsEqualTo(2);
        await Assert.That(summary.OpenedSections).IsEqualTo(0);
        await Assert.That(summary.ActiveSections).IsEqualTo(4);

        long revBefore = form.InputRevision;
        form.RecordSectionOpened("db-conn");
        form.SetWorkspaceDensity(WorkspaceDensity.Compact);
        form.SetWorkspaceNamingMode(WorkspaceNamingMode.Technical);
        form.SetConfigureLayoutMode(ConfigureLayoutMode.AllSections);
        form.SetWorkspaceStage(WorkspaceStage.Review);
        await Assert.That(form.InputRevision).IsEqualTo(revBefore);
        await Assert.That(form.Projection.ProgressSummary.OpenedSections).IsEqualTo(1);
        await Assert.That(form.ConfigureLayoutMode).IsEqualTo(ConfigureLayoutMode.AllSections);
        await Assert.That(form.WorkspaceStage).IsEqualTo(WorkspaceStage.Review);
    }

    [Test]
    public async Task WizardNavigationComputesStepOrderAndNextRequiredErrorUnvisitedJumps()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        await Assert.That(form.SelectExperience("guidedWizard")).IsTrue();

        WorkspaceNavigationProjection nav = form.Projection.Navigation;
        await Assert.That(nav.IsWizardNavigation).IsTrue();
        await Assert.That(nav.WizardStepIndex).IsEqualTo(0);
        await Assert.That(nav.WizardStepCount).IsEqualTo(4);
        await Assert.That(nav.CurrentSectionId).IsEqualTo("db-conn");
        await Assert.That(nav.CanAdvanceWizardStep).IsTrue();
        await Assert.That(nav.NextStepTitle).IsEqualTo("Database Security");

        form.RecordSectionOpened("db-conn");
        await Assert.That(form.Projection.Navigation.NextUnvisitedSectionId).IsEqualTo("db-sec");
        await Assert.That(form.Projection.Navigation.NextRequiredSectionId).IsEqualTo("db-sec");

        form.EditValue(["optionalPort"], "99999"); // max is 65535 -> Invalid
        await Assert.That(form.Projection.Navigation.NextErrorSectionId).IsEqualTo("optional-sec");

        form.RecordSectionOpened("optional-sec");
        await Assert.That(form.Projection.Navigation.WizardStepIndex).IsEqualTo(2);
    }

    [Test]
    public async Task ContextSummaryAndNextActionableDiagnosticReflectAtomicScopeTransitionsAndRejectStaleRevision()
    {
        using var form = new DefinitionFormModel(DeploymentScopeDefinition().Preparation);
        var initialSummary = form.Projection.ContextSummary;
        await Assert.That(initialSummary).IsNotNull();
        await Assert.That(initialSummary!.RecipeId).IsEqualTo("standalone");
        await Assert.That(initialSummary.ScopeId).IsEqualTo("all");
        await Assert.That(initialSummary.Summary).IsEqualTo("Standalone · All components");
        await Assert.That(string.Join("|", initialSummary.ComponentTitles)).IsEqualTo("Worker|Dashboard");
        await Assert.That(string.Join("|", initialSummary.ArtifactFileNames)).IsEqualTo("dashboard.json|worker.json");

        // Next actionable diagnostic prioritizes active missing required work.
        var nextDiag = form.GetNextActionableDiagnostic();
        await Assert.That(nextDiag).IsNotNull();
        await Assert.That(nextDiag!.FieldId).IsEqualTo("worker");

        long staleRevision = form.InputRevision;
        await Assert.That(form.SelectConfigurationContext(recipeId: "split", scopeId: "dashboard")).IsTrue();
        await Assert.That(form.Projection.ContextSummary!.Summary).IsEqualTo("Separate processes · Dashboard only");
        await Assert.That(string.Join("|", form.Projection.ContextSummary.ComponentTitles)).IsEqualTo("Dashboard");
        await Assert.That(string.Join("|", form.Projection.ContextSummary.ArtifactFileNames)).IsEqualTo("dashboard.json");
        await Assert.That(form.Projection.ProgressSummary.TotalRequired).IsEqualTo(0);
        await Assert.That(form.Projection.ProgressSummary.RequiredPercent).IsNull();
        await Assert.That(form.Projection.SectionStatuses["configure"].Progress.Percent).IsNull();
        await Assert.That(form.GetNextActionableDiagnostic()).IsNull();

        // Late context confirmation from a superseded revision is rejected without mutating state.
        long currentRevision = form.InputRevision;
        await Assert.That(form.SelectConfigurationContext(recipeId: "standalone", scopeId: "all", staleRevision)).IsFalse();
        await Assert.That(form.InputRevision).IsEqualTo(currentRevision);
        await Assert.That(form.Projection.ContextSummary.ScopeId).IsEqualTo("dashboard");
    }

    [Test]
    public async Task OptionalValidationErrorsPreventIsReadyForExportAndCountDistinctly()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation, DefinitionSessionPrivacy.BrowserSecretsEnabled);
        form.EditValue(DefinitionPath.FromSegments(["database", "host"]), "db.local");
        form.EditValue(DefinitionPath.FromSegments(["database", "password"]), "synthetic-valid-password-24chars");

        WorkspaceProgressSummary cleanSummary = form.Projection.ProgressSummary;
        await Assert.That(cleanSummary.ReadyRequired).IsEqualTo(2);
        await Assert.That(cleanSummary.TotalRequired).IsEqualTo(2);
        await Assert.That(cleanSummary.OptionalInvalidCount).IsEqualTo(0);
        await Assert.That(cleanSummary.TotalInvalidCount).IsEqualTo(0);
        await Assert.That(cleanSummary.IsReadyForExport).IsTrue();

        // Invalid unparsed draft on an optional setting blocks export readiness (S01).
        form.EditValue(["optionalPort"], "not-an-integer");
        WorkspaceProgressSummary draftErrorSummary = form.Projection.ProgressSummary;
        await Assert.That(draftErrorSummary.ReadyRequired).IsEqualTo(2);
        await Assert.That(draftErrorSummary.RequiredPercent).IsEqualTo(100);
        await Assert.That(draftErrorSummary.OptionalInvalidCount).IsEqualTo(1);
        await Assert.That(draftErrorSummary.TotalInvalidCount).IsEqualTo(1);
        await Assert.That(draftErrorSummary.RequiredInvalidCount).IsEqualTo(0);
        await Assert.That(draftErrorSummary.IsReadyForExport).IsFalse();

        // Out-of-range schema validation error on an optional setting also blocks export readiness.
        form.EditValue(["optionalPort"], "99999");
        WorkspaceProgressSummary rangeErrorSummary = form.Projection.ProgressSummary;
        await Assert.That(rangeErrorSummary.OptionalInvalidCount).IsEqualTo(1);
        await Assert.That(rangeErrorSummary.TotalInvalidCount).IsEqualTo(1);
        await Assert.That(rangeErrorSummary.IsReadyForExport).IsFalse();

        // Fixing the optional value restores export readiness.
        form.EditValue(["optionalPort"], "8080");
        await Assert.That(form.Projection.ProgressSummary.OptionalInvalidCount).IsEqualTo(0);
        await Assert.That(form.Projection.ProgressSummary.IsReadyForExport).IsTrue();
    }

    [Test]
    public async Task ErrorNavigationExcludesMissingWorkWithoutMutatingTheForm()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);
        form.EditValue(["optionalPort"], "invalid-port");
        long revision = form.InputRevision;

        WorkspaceActionableTarget? required = form.ResolveNextRequiredTarget("db-sec");
        WorkspaceActionableTarget? error = form.ResolveNextErrorTarget("db-sec");

        await Assert.That(required?.DefinitionPath.ToPointer()).IsEqualTo("/database/password");
        await Assert.That(error?.DefinitionPath.ToPointer()).IsEqualTo("/optionalPort");
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        form.ResetValue(["optionalPort"]);
        await Assert.That(form.ResolveNextErrorTarget()).IsNull();
    }

    [Test]
    public async Task ResolveNextActionableTargetReturnsExactControlCoordinatesAndSetSectionReviewedClearsNewlyRelevant()
    {
        using var form = new DefinitionFormModel(SplitPointerWizardDefinition().Preparation, DefinitionSessionPrivacy.BrowserNoSecrets);

        // Input error on optionalPort resolves exact (SectionId, DefinitionPath, FieldId).
        form.EditValue(["optionalPort"], "bad-port");
        WorkspaceActionableTarget? errorTarget = form.ResolveNextActionableTarget();
        await Assert.That(errorTarget).IsNotNull();
        await Assert.That(errorTarget!.SectionId).IsEqualTo("optional-sec");
        await Assert.That(errorTarget.DefinitionPath).IsEqualTo(DefinitionPath.FromSegments(["optionalPort"]));
        await Assert.That(errorTarget.FieldId).IsEqualTo("optionalPort");
        await Assert.That(errorTarget.IsBlockingError).IsTrue();
        await Assert.That(errorTarget.CanEdit).IsTrue();

        // Clearing optional error surfaces missing required /database/host in db-conn and locked /database/password in db-sec.
        form.ResetValue(["optionalPort"]);
        WorkspaceActionableTarget? hostTarget = form.ResolveNextActionableTarget();
        await Assert.That(hostTarget).IsNotNull();
        await Assert.That(hostTarget!.SectionId).IsEqualTo("db-conn");
        await Assert.That(hostTarget.DefinitionPath).IsEqualTo(DefinitionPath.FromSegments(["database", "host"]));
        await Assert.That(hostTarget.FieldId).IsEqualTo("database");
        await Assert.That(hostTarget.IsBlockingError).IsFalse();
        await Assert.That(hostTarget.CanEdit).IsTrue();

        WorkspaceActionableTarget? secretTarget = form.ResolveNextActionableTarget("db-sec");
        await Assert.That(secretTarget).IsNotNull();
        await Assert.That(secretTarget!.SectionId).IsEqualTo("db-sec");
        await Assert.That(secretTarget.DefinitionPath).IsEqualTo(DefinitionPath.FromSegments(["database", "password"]));
        await Assert.That(secretTarget.FieldId).IsEqualTo("database");
        await Assert.That(secretTarget.CanEdit).IsFalse();

        // Marking reviewed clears HasNewlyRelevantSettings after downgrade (S02).
        form.SetSectionReviewed("identity-sec");
        form.EditValue(["enableExtraIdentity"], "true");
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].HasNewlyRelevantSettings).IsTrue();

        await Assert.That(form.SetSectionReviewed("identity-sec")).IsTrue();
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].Coverage).IsEqualTo(SectionReviewCoverage.Reviewed);
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].HasNewlyRelevantSettings).IsFalse();

        // Explicit inspection acknowledgement clears HasNewlyRelevantSettings without marking Reviewed.
        form.EditValue(["enableExtraIdentity"], "false");
        form.SetSectionReviewed("identity-sec");
        form.EditValue(["enableExtraIdentity"], "true");
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].HasNewlyRelevantSettings).IsTrue();
        await Assert.That(form.RecordSectionOpened("identity-sec", acknowledgeNewlyRelevant: true)).IsTrue();
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].Coverage).IsEqualTo(SectionReviewCoverage.Opened);
        await Assert.That(form.Projection.SectionStatuses["identity-sec"].HasNewlyRelevantSettings).IsFalse();
    }

    private static Definition DeploymentScopeDefinition() => DefinitionSourceCodec.ParseJson(Encoding.UTF8.GetBytes("""
        {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
         "identity":{"familyId":"d66d02af-6a66-4396-9717-452e8eb9541b","revision":1},
         "project":{"id":"example.scope","name":"Worker and dashboard"},"applicationVersions":["1.0"],
         "entryPoints":["worker","dashboard"],
         "configuration":{"type":"object","additionalProperties":false,"required":["worker"],"x-configurator":{"sensitivity":"public"},
          "properties":{
           "recipe":{"type":"string","enum":["standalone","split"],"x-configurator":{"sensitivity":"public","initialValue":"standalone"}},
           "scope":{"type":"string","enum":["all","worker","dashboard"],"x-configurator":{"sensitivity":"public","initialValue":"all"}},
           "worker":{"type":"string","x-configurator":{"sensitivity":"secret"}},
           "dashboard":{"type":"string","x-configurator":{"sensitivity":"public","initialValue":"synthetic-dashboard"}}}},
         "deployment":{"recipePointer":"/recipe","scopePointer":"/scope",
          "components":[{"id":"worker","title":"Worker"},{"id":"dashboard","title":"Dashboard"}],
          "recipes":[{"id":"standalone","title":"Standalone","scopes":[
           {"id":"all","title":"All components","componentIds":["worker","dashboard"],"artifactIds":["worker","dashboard"]}]},
           {"id":"split","title":"Separate processes","scopes":[
            {"id":"all","title":"All components","componentIds":["worker","dashboard"],"artifactIds":["worker","dashboard"]},
            {"id":"worker","title":"Worker only","componentIds":["worker"],"artifactIds":["worker"]},
            {"id":"dashboard","title":"Dashboard only","componentIds":["dashboard"],"artifactIds":["dashboard"]}]}]},
         "outputs":{
          "worker.json":{"id":"worker","format":"json","consumerIds":["worker"],"projection":{"op":"object","members":{
           "value":{"op":"copy","reference":{"scope":"root","path":"/worker"}}}}},
          "dashboard.json":{"id":"dashboard","format":"json","consumerIds":["dashboard"],"projection":{"op":"object","members":{
           "value":{"op":"copy","reference":{"scope":"root","path":"/dashboard"}}}}}}}
        """));

    private static Definition SplitPointerWizardDefinition() => DefinitionCodec.ParseJson(Encoding.UTF8.GetBytes("""
    {
      "schemaVersion": "0.0.1",
      "profile": "bounded-v0.0.1",
      "familyId": "6f84708c-227a-42db-a9a2-f5870a1eb101",
      "revision": 1,
      "project": { "id": "nav-test", "publisher": "example", "name": "Navigation Test" },
      "applicationVersions": ["1.0.0"],
      "entryPoints": ["setup"],
      "locales": ["en"],
      "configuration": {
        "type": "object",
        "additionalProperties": false,
        "x-configurator": { "sensitivity": "public" },
        "required": ["database"],
        "properties": {
          "database": {
            "type": "object",
            "additionalProperties": false,
            "required": ["host", "password"],
            "x-configurator": { "sensitivity": "public", "detail": "basic", "initialValue": {} },
            "properties": {
              "host": { "type": "string", "title": "Database Host", "x-configurator": { "sensitivity": "public", "detail": "basic" } },
              "password": {
                "type": "string",
                "title": "Database Password",
                "minLength": 24,
                "x-configurator": {
                  "sensitivity": "secret",
                  "detail": "basic",
                  "secret": {
                    "kind": "password",
                    "acquisition": "local",
                    "constraints": { "characterSet": "ascii-printable" },
                    "generation": { "length": 24 }
                  }
                }
              }
            }
          },
          "optionalPort": {
            "type": "integer",
            "title": "Optional Port",
            "minimum": 1,
            "maximum": 65535,
            "x-configurator": { "sensitivity": "public", "detail": "standard" }
          },
          "enableExtraIdentity": {
            "type": "boolean",
            "title": "Enable Extra Identity",
            "x-configurator": { "sensitivity": "public", "detail": "basic", "initialValue": false }
          },
          "extraIssuer": {
            "type": "string",
            "title": "Extra Issuer",
            "x-configurator": {
              "sensitivity": "public",
              "detail": "standard",
              "applicableWhen": { "op": "equals", "reference": { "scope": "root", "path": "/enableExtraIdentity" }, "value": true }
            }
          }
        }
      },
      "presentation": {
        "defaultJourney": "guidedWizard",
        "navigation": "wizard",
        "sections": [
          { "id": "db-conn", "title": "Database Connection", "detail": "basic", "pointers": ["/database/host"] },
          { "id": "db-sec", "title": "Database Security", "detail": "basic", "pointers": ["/database/password"] },
          { "id": "optional-sec", "title": "Optional Tuning", "detail": "standard", "pointers": ["/optionalPort"] },
          { "id": "identity-sec", "title": "Identity", "detail": "standard", "pointers": ["/enableExtraIdentity", "/extraIssuer"] }
        ],
        "journeys": [
          { "id": "guidedWizard", "title": "Guided Wizard", "sections": ["db-conn", "db-sec", "optional-sec", "identity-sec"] },
          { "id": "allSections", "title": "All Sections", "sections": ["db-conn", "db-sec", "optional-sec", "identity-sec"] }
        ]
      },
      "artifacts": [
        { "id": "out", "format": "json", "fileName": "out.json", "targetUpdateMode": "create", "restartRequirement": "none", "projection": { "op": "literal", "value": {} } }
      ],
      "requiredCapabilities": [
        "predicate.root", "projection.literal", "schema.boolean", "schema.bounds",
        "schema.integer", "schema.object", "schema.secret", "schema.string", "values.initial"
      ]
    }
    """));
}
