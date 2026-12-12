namespace Configurator.Presentation.Tests;

using System.Text.Json;
using Configurator.Core.Definitions;

internal sealed class DefinitionConstraintAndTouchedTimingTests
{
    [Test]
    [Arguments("error", true)]
    [Arguments("warning", false)]
    public async Task RelationshipNavigatesToItsDeclaredFieldWithTheRightSeverity(string severity, bool blocking)
    {
        using DefinitionFormModel form = Form(severity);
        await Assert.That(form.SetValue(["label"], JsonSerializer.SerializeToElement("not ready"))).IsTrue();
        await Assert.That(form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).IsTrue();
        DefinitionDiagnostic diagnostic = form.Validate().Diagnostics.Single(item => item.ConstraintId == "required-mode");

        WorkspaceActionableTarget? target = form.ResolveActionableTarget(diagnostic);

        await Assert.That(target?.FieldId).IsEqualTo("mode");
        await Assert.That(target?.DefinitionPath).IsEqualTo(DefinitionPath.Parse("/mode"));
        await Assert.That(target?.IsBlockingError).IsEqualTo(blocking);
        await Assert.That(target?.CanEdit).IsTrue();
    }

    [Test]
    public async Task DisclosedRequiredFieldKeepsReadinessWithoutPrematureInlineCorrection()
    {
        using DefinitionFormModel form = Form("warning");
        await Assert.That(form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).IsTrue();
        DefinitionValidationResult validation = form.Validate();

        await Assert.That(validation.IsReady).IsFalse();
        await Assert.That(validation.Diagnostics.Any(item => item.Code == "value-required" && item.FieldId == "mode"))
            .IsTrue();
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required))
            .IsFalse();
        long before = form.GetRootScalarEpoch("mode");
        form.MarkFieldTouched(DefinitionPath.Parse("/mode"));
        await Assert.That(form.GetRootScalarEpoch("mode") > before).IsTrue();
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required))
            .IsTrue();
    }

    [Test]
    public async Task CrossFieldRelationshipChangesAffectedRootEpochWithoutAnEditToThatField()
    {
        using DefinitionFormModel form = Form("warning");
        await Assert.That(form.SetValue(["label"], JsonSerializer.SerializeToElement("not ready"))).IsTrue();
        long baseline = form.GetRootScalarEpoch("label");
        await Assert.That(form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).IsTrue();

        long failed = form.GetRootScalarEpoch("label");
        await Assert.That(failed > baseline).IsTrue();
        await Assert.That(form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: false))).IsTrue();
        await Assert.That(form.GetRootScalarEpoch("label") > failed).IsTrue();
    }

    [Test]
    public async Task ExplicitCheckRevealsInlineCorrectionWithoutChangingReadiness()
    {
        using DefinitionFormModel form = Form("warning");
        await Assert.That(form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true))).IsTrue();
        long before = form.GetRootScalarEpoch("mode");
        long revision = form.InputRevision;

        await Assert.That(form.CheckConfiguration().IsReady).IsFalse();

        await Assert.That(form.GetRootScalarEpoch("mode") > before).IsTrue();
        await Assert.That(form.InputRevision).IsEqualTo(revision);
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required))
            .IsTrue();
    }

    [Test]
    public async Task AdvisoryUsesLocalizedPublicGuidanceWithoutAddingInvalidProgress()
    {
        using DefinitionFormModel form = Form("warning");
        form.SetValue(["label"], JsonSerializer.SerializeToElement("not ready"));
        form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true));
        form.SetValue(["mode"], JsonSerializer.SerializeToElement("manual"));

        DefinitionConstraintNotice notice = form.GetFieldValidation(["label"]).Constraints.Single();
        await Assert.That(notice.Message).IsEqualTo("Choose the mode.");
        await Assert.That(form.Validate().IsReady).IsTrue();
        await Assert.That(form.ResolveNextErrorTarget(form.Sections[0].Id)).IsNull();
        await Assert.That(form.SelectLocale("ar")).IsTrue();
        await Assert.That(form.GetFieldValidation(["label"]).Constraints.Single().Message).IsEqualTo("اختر الوضع.");
        await Assert.That(form.Projection.SectionStatuses.Values.SelectMany(section => section.Constraints)
            .Any(constraint => constraint.Id == "required-mode" && constraint.Title == "راجع الوضع")).IsTrue();
        await Assert.That(form.Projection.SectionStatuses.Values.All(section => section.Progress.Invalid == 0)).IsTrue();
    }

    [Test]
    public async Task ReplacingAnswersClearsTheExplicitCheck()
    {
        using DefinitionFormModel form = Form("warning");
        form.SetValue(["enabled"], JsonSerializer.SerializeToElement(value: true));
        form.CheckConfiguration();
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons).Contains(DefinitionFieldCorrectionReason.Required);

        await Assert.That(form.SetValue(DefinitionPath.Parse(""), JsonSerializer.SerializeToElement(new { enabled = true }))).IsTrue();

        await Assert.That(form.Validate().IsReady).IsFalse();
        await Assert.That(form.GetFieldValidation(["mode"]).Reasons.Contains(DefinitionFieldCorrectionReason.Required)).IsFalse();
    }

    private static DefinitionFormModel Form(string severity) => new(DefinitionSourceCodec.ParseJson(
        System.Text.Encoding.UTF8.GetBytes($$$$"""
            {"$schema":"urn:islamu:configurator:authoring:v0.0.1",
             "identity":{"familyId":"198d708d-caba-4e48-a00d-b06242151616","revision":1},
             "project":{"id":"constraints","name":"Constraints"},"applicationVersions":["1"],
             "localization":{"defaultLocale":"en","translations":{"ar":{"direction":"rtl","overrides":{
               "/configuration/x-configurator/constraints/0/title":"راجع الوضع",
               "/configuration/x-configurator/constraints/0/message":"اختر الوضع."
             } } } },
             "configuration":{"type":"object","additionalProperties":false,
             "x-configurator":{"sensitivity":"public","constraints":[
               {"id":"required-mode","severity":"{{{{severity}}}}","title":"Review mode","message":"Choose the mode.",
                "targets":["/mode","/label"],
                "when":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true},
                "assert":{"op":"equals","reference":{"scope":"root","path":"/label"},"value":"ready"}}]},
             "properties":{
               "enabled":{"type":"boolean","x-configurator":{"sensitivity":"public","initialValue":false}},
               "mode":{"type":"string","x-configurator":{
                 "applicableWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true},
                 "requiredWhen":{"op":"equals","reference":{"scope":"root","path":"/enabled"},"value":true}}},
               "label":{"type":"string"}
             }},"outputs":{"config.json":{"format":"json"}}}
            """)).Preparation);
}
