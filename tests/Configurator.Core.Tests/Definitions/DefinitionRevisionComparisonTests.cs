namespace Configurator.Core.Tests.Definitions;

using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

internal sealed class DefinitionRevisionComparisonTests
{
    [Test]
    public async Task IdenticalDefinitionsReportZeroChangesAndCanonicalIdentity()
    {
        Definition baseline = DefinitionAuthoringTests.Compile();
        Definition candidate = DefinitionAuthoringTests.Compile();

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate);

        await Assert.That(report.SameFamily).IsTrue();
        await Assert.That(report.CanonicalIdentical).IsTrue();
        await Assert.That(report.HasBehavioralChanges).IsFalse();
        await Assert.That(report.HasDisplayOnlyChanges).IsFalse();
        await Assert.That(report.Changes.Count).IsEqualTo(0);
        await Assert.That(report.BaselineDigest).IsEqualTo(baseline.Digest.Value);
        await Assert.That(report.CandidateDigest).IsEqualTo(candidate.Digest.Value);
    }

    [Test]
    public async Task BehavioralChangesAndDisplayOnlyEditsSeparateCleanlyWithoutGuessingRenames()
    {
        JsonObject baseJson = JsonNode.Parse(DefinitionAuthoringTests.Source)!.AsObject();
        JsonObject props = baseJson["configuration"]!["properties"]!.AsObject();
        props["SERVICE_PORT"]!["title"] = "Service Port";
        props["SERVICE_PORT"]!["minimum"] = 1024;
        props["SERVICE_HOST"] = JsonNode.Parse("""
            {"type":"string","title":"Service Host","description":"Bind hostname.",
             "x-configurator":{"sensitivity":"public","initialValue":"localhost"}}
            """);
        props["OPTIONAL_FLAG"] = JsonNode.Parse("""
            {"type":"boolean","title":"Optional Flag",
             "x-configurator":{"sensitivity":"public","initialValue":false}}
            """);
        props["LEGACY_SETTING"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"sensitivity":"public"}}
            """);

        JsonObject nextJson = baseJson.DeepClone().AsObject();
        nextJson["identity"]!["revision"] = 2;
        JsonObject nextProps = nextJson["configuration"]!["properties"]!.AsObject();
        // Display-only title edit on SERVICE_HOST
        nextProps["SERVICE_HOST"]!["title"] = "Public Bind Hostname";
        // Behavioral constraint + initialValue edit on SERVICE_PORT
        nextProps["SERVICE_PORT"]!["minimum"] = 2048;
        nextProps["SERVICE_PORT"]!["x-configurator"]!["initialValue"] = 9090;
        // Behavioral sensitivity escalation + secret policy change on SERVICE_TOKEN
        nextProps["SERVICE_TOKEN"]!["x-configurator"]!["secret"] = JsonNode.Parse("""
            {"kind":"opaque-token","acquisition":"local","encoding":"base64url","generation":{"bytes":32}}
            """);
        // Behavioral sensitivity escalation on SERVICE_HOST (public -> secret, remove initialValue)
        nextProps["SERVICE_HOST"]!["x-configurator"]!["sensitivity"] = "secret";
        nextProps["SERVICE_HOST"]!["x-configurator"]!.AsObject().Remove("initialValue");
        // Behavioral activation + requiredness change on OPTIONAL_FLAG
        nextProps["OPTIONAL_FLAG"]!["x-configurator"]!["applicableWhen"] = JsonNode.Parse("""
            {"op":"exists","reference":{"scope":"root","path":"/SERVICE_PORT"}}
            """);
        nextJson["configuration"]!["required"]!.AsArray().Add("OPTIONAL_FLAG");
        // Field removal + addition (must NOT guess rename!)
        nextProps.Remove("LEGACY_SETTING");
        nextProps["NEW_SETTING"] = JsonNode.Parse("""
            {"type":"string","x-configurator":{"sensitivity":"public"}}
            """);
        // Output mapping modification + output addition
        nextJson["outputs"]![".env"]!["bindings"]!["SERVICE_HOST"] = JsonNode.Parse("""
            {"scope":"root","path":"/SERVICE_HOST"}
            """);
        nextJson["outputs"]!["extra.json"] = JsonNode.Parse("""
            {"id":"extra","format":"json"}
            """);

        Definition baseline = DefinitionAuthoringTests.Compile(baseJson.ToJsonString());
        Definition candidate = DefinitionAuthoringTests.Compile(nextJson.ToJsonString());

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate);

        await Assert.That(report.SameFamily).IsTrue();
        await Assert.That(report.CanonicalIdentical).IsFalse();
        await Assert.That(report.HasBehavioralChanges).IsTrue();
        await Assert.That(report.HasDisplayOnlyChanges).IsTrue();

        // Display-only edit classified strictly as DisplayOnly
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.DisplayOnly,
            Category: DefinitionRevisionChangeCategory.DisplayTextChanged,
            Path: "/configuration/properties/SERVICE_HOST",
            Detail: "modified"));

        // Behavioral classifications
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.ConstraintChanged,
            Path: "/configuration/properties/SERVICE_PORT",
            Detail: "modified"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.InitialValueChanged,
            Path: "/configuration/properties/SERVICE_PORT",
            Detail: "modified"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.SensitivityChanged,
            Path: "/configuration/properties/SERVICE_HOST",
            Detail: "public->secret"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.SecretPolicyChanged,
            Path: "/configuration/properties/SERVICE_TOKEN",
            Detail: "added"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.ActivationChanged,
            Path: "/configuration/properties/OPTIONAL_FLAG",
            Detail: "added"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.RequirednessChanged,
            Path: "/configuration/properties/OPTIONAL_FLAG",
            Detail: "added"));

        // Zero guessed renames: strict removal + addition
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.FieldRemoved,
            Path: "/configuration/properties/LEGACY_SETTING",
            Detail: "removed"));
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.FieldAdded,
            Path: "/configuration/properties/NEW_SETTING",
            Detail: "added"));

        // Output changes keyed by artifact ID
        await Assert.That(report.Changes.Any(change =>
            change.Impact == DefinitionRevisionImpactKind.Behavioral
            && change.Category == DefinitionRevisionChangeCategory.OutputMappingChanged)).IsTrue();
        await Assert.That(report.Changes).Contains(new DefinitionRevisionChange(
            DefinitionRevisionImpactKind.Behavioral,
            Category: DefinitionRevisionChangeCategory.OutputAdded,
            Path: "/artifacts/extra",
            Detail: "added"));
    }

    [Test]
    public async Task PureDisplayTextEditReportsOnlyDisplayOnlyChanges()
    {
        JsonObject baseJson = JsonNode.Parse(DefinitionAuthoringTests.Source)!.AsObject();
        JsonObject nextJson = baseJson.DeepClone().AsObject();
        nextJson["identity"]!["revision"] = 2;
        nextJson["configuration"]!["properties"]!["SERVICE_PORT"]!["title"] = "Updated Port Label";
        nextJson["configuration"]!["properties"]!["SERVICE_PORT"]!["description"] = "Updated operator help.";

        Definition baseline = DefinitionAuthoringTests.Compile(baseJson.ToJsonString());
        Definition candidate = DefinitionAuthoringTests.Compile(nextJson.ToJsonString());

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate);

        await Assert.That(report.HasBehavioralChanges).IsFalse();
        await Assert.That(report.HasDisplayOnlyChanges).IsTrue();
        await Assert.That(report.Changes.All(change => change.Impact == DefinitionRevisionImpactKind.DisplayOnly)).IsTrue();
    }

    [Test]
    public async Task RemovedOutputIsBehavioralWhileRetainedOutputTitleIsDisplayOnly()
    {
        JsonObject source = JsonNode.Parse(DefinitionAuthoringTests.Source)!.AsObject();
        JsonObject outputs = source["outputs"]!.AsObject();
        outputs[".env"]!["id"] = "primary";
        outputs[".env"]!["title"] = "Primary output";
        outputs["obsolete.json"] = JsonNode.Parse("""
            {"id":"obsolete","format":"json"}
            """);
        Definition baseline = DefinitionAuthoringTests.Compile(source.ToJsonString());

        source["identity"]!["revision"] = 2;
        outputs.Remove("obsolete.json");
        outputs[".env"]!["title"] = "Renamed primary output";
        Definition candidate = DefinitionAuthoringTests.Compile(source.ToJsonString());

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate);

        DefinitionRevisionChange[] expected =
        [
            new(DefinitionRevisionImpactKind.Behavioral, DefinitionRevisionChangeCategory.OutputRemoved,
                Path: "/artifacts/obsolete", Detail: "removed"),
            new(DefinitionRevisionImpactKind.DisplayOnly, DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: "/artifacts/primary", Detail: "modified")
        ];
        await Assert.That(report.Changes).IsEquivalentTo(expected);
    }

    [Test]
    public async Task ApplicationVersionChangesBehaviorWhileProjectNameChangesDisplay()
    {
        JsonObject source = JsonNode.Parse(DefinitionAuthoringTests.Source)!.AsObject();
        Definition baseline = DefinitionAuthoringTests.Compile(source.ToJsonString());

        source["identity"]!["revision"] = 2;
        source["applicationVersions"] = new JsonArray("2.0");
        source["project"]!["name"] = "Renamed Service";
        Definition candidate = DefinitionAuthoringTests.Compile(source.ToJsonString());

        DefinitionRevisionComparisonReport report = DefinitionRevisionComparison.Compare(baseline: baseline, candidate: candidate);

        DefinitionRevisionChange[] expected =
        [
            new(DefinitionRevisionImpactKind.Behavioral, DefinitionRevisionChangeCategory.CapabilityChanged,
                Path: "/applicationVersions", Detail: "modified"),
            new(DefinitionRevisionImpactKind.DisplayOnly, DefinitionRevisionChangeCategory.DisplayTextChanged,
                Path: "/project", Detail: "modified")
        ];
        await Assert.That(report.Changes).IsEquivalentTo(expected);
    }
}
