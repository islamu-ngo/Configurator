using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed partial class CliContractTests
{
    [Test]
    public async Task MixedDefinitionDiscriminatorsRejectBeforeReadingAnswersOrCreatingOutput()
    {
        var io = new CliFixture();
        JsonObject mixed = JsonNode.Parse(CliFixture.Definition)!.AsObject();
        mixed["schemaVersion"] = "0.0.1";
        io.Files["definition.json"] = System.Text.Encoding.UTF8.GetBytes(mixed.ToJsonString());
        io.Files.Remove("answers.json");

        CliExitCode exit = await io.ArtifactAsync("create", options: ["--output", "prepared.json"])
            .ConfigureAwait(continueOnCapturedContext: true);

        await Assert.That(exit).IsEqualTo(CliExitCode.Data);
        await Assert.That(io.Files.ContainsKey("prepared.json")).IsFalse();
        await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
    }

    [Test]
    public async Task MachineInformationKeepsItsCapabilitiesWhenCallerReusesTheInputBuffer()
    {
        string[] capabilities = ["synthetic-capability"];
        var info = CliDiscoveryHandlers.BuildInfo(protectedWriteAvailable: false) with { Capabilities = capabilities };
        capabilities[0] = "replacement";

        var json = System.Text.Json.JsonSerializer.SerializeToElement(info, CliJsonContext.Default.CliMachineInfo);
        await Assert.That(json.GetProperty("capabilities")[0].GetString()).IsEqualTo("synthetic-capability");
    }

    [Test]
    public async Task PlannedResultKeepsItsReceiptsWhenCallerReusesTheArtifactList()
    {
        var artifacts = new List<CliMachineArtifact>
        {
            CliResults.Artifact(kind: "catalogue", mediaType: "application/json", "[]"u8, sensitivity: "public", pathIntent: "stdout", writeStatus: "planned")
        };
        var result = CliResults.Success(artifacts);
        artifacts.Clear();

        var receipt = result.Artifacts.Single();
        await Assert.That(receipt.Id).IsEqualTo("catalogue");
        await Assert.That(receipt.Installation).IsEqualTo("not-applicable");
        await Assert.That(receipt.Verification).IsEqualTo("not-applicable");
    }

    [Test]
    public async Task MachineVerifierRejectsFramingControlsAndValueBearingObjects()
    {
        byte[] good = CliMachineFixture.GoodFixture();
        await Assert.That(CliMachineContractVerifier.Validate(good)).IsEmpty();
        byte[][] vectors =
        [
            [.. good.AsSpan(start: 0, length: good.Length - 1), .. "{}\n"u8],
            [0xEF, 0xBB, 0xBF, .. good],
            [0x1B, .. good],
            CliMachineFixture.Mutate(root => root["message"] = "localized"),
            CliMachineFixture.Mutate(root => root["diagnostics"] = new JsonArray(new JsonObject
            {
                ["code"] = "invalid-artifact", ["path"] = "/input", ["severity"] = "error", ["value"] = "present"
            })),
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["body"] = "present"),
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["bytes"] = 1)
        ];
        foreach (byte[] vector in vectors)
            await Assert.That(CliMachineContractVerifier.Validate(vector).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task MachineContractRequiresIndependentNativeFactsAndRejectsStdoutInstallationClaims()
    {
        foreach (string name in new[] { "installation", "verification" })
        {
            byte[] missing = CliMachineFixture.Mutate(root => root["artifacts"]![0]!.AsObject().Remove(name));
            await Assert.That(CliMachineContractVerifier.Validate(missing)).Contains("machine-required:$.artifacts[]");
        }
        byte[] stdoutClaim = CliMachineFixture.Mutate(root =>
        {
            root["artifacts"]![0]!["pathIntent"] = "stdout";
            root["artifacts"]![0]!["writeStatus"] = "written";
            root["artifacts"]![0]!["installation"] = "established";
            root["artifacts"]![0]!["verification"] = "succeeded";
        });
        await Assert.That(CliMachineContractVerifier.Validate(stdoutClaim)).Contains("machine-publication-facts");
        foreach ((string installation, string verification) in new[]
        {
            ("established", "not-attempted"), ("not-established", "succeeded"), ("not-attempted", "failed"), ("unknown", "succeeded")
        })
        {
            byte[] inconsistent = CliMachineFixture.Mutate(root =>
            {
                root["artifacts"]![0]!["pathIntent"] = "output";
                root["artifacts"]![0]!["writeStatus"] = "written";
                root["artifacts"]![0]!["installation"] = installation;
                root["artifacts"]![0]!["verification"] = verification;
            });
            await Assert.That(CliMachineContractVerifier.Validate(inconsistent)).Contains("machine-publication-facts");
        }
        JsonObject schema = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        schema["$defs"]!["artifact"]!["properties"]!["verification"]!["enum"] = new JsonArray("succeeded", "unknown");
        await Assert.That(CliMachineSchema.InspectSchema(schema)).Contains("schema-publication-vocabulary");
        schema["$defs"]!["artifact"]!["properties"]!.AsObject().Remove("installation");
        await Assert.That(CliMachineSchema.InspectSchema(schema)).Contains("schema-object-contract:$.artifacts[]");
    }

    [Test]
    public async Task MachineVerifierRejectsDigestExitOrderingReadinessAndBoundsBreakers()
    {
        byte[][] vectors =
        [
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["digest"] = "ABC"),
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["digest"] = new string('a', 64) + "\n"),
            CliMachineFixture.Mutate(root => root["status"] = "unknown"),
            CliMachineFixture.Mutate(root => root["exitCode"] = 4),
            CliMachineFixture.Mutate(root =>
            {
                root["coverage"]!["coveredCount"] = 2;
                AddCoverageDetail(root)["coverage"] = new JsonArray(CoverageEntry("z"), CoverageEntry("a"));
            }),
            CliMachineFixture.Mutate(root =>
            {
                root["coverage"]!["coveredCount"] = 2;
                AddCoverageDetail(root)["coverage"] = new JsonArray(CoverageEntry("a"), CoverageEntry("a"));
            }),
            CliMachineFixture.Mutate(root => root["readiness"] = new JsonObject
            {
                ["state"] = "ready", ["missingCount"] = 1, ["blockedCount"] = 0
            }),
            CliMachineFixture.Mutate(root => root["diagnostics"] = new JsonArray(new JsonObject
            {
                ["code"] = new string('a', 97), ["path"] = "/input", ["severity"] = "error"
            }))
        ];
        foreach (byte[] vector in vectors)
            await Assert.That(CliMachineContractVerifier.Validate(vector).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task MachineVerifierRequiresEveryCompactSummaryField()
    {
        foreach (string name in new[] { "completion", "preparation", "targetAcceptance", "cleanup", "delivery",
            "diagnosticsTotal", "diagnosticsOmitted", "detailDigest" })
        {
            byte[] missing = CliMachineFixture.Mutate(root => root.Remove(name));
            await Assert.That(CliMachineContractVerifier.Validate(missing)).Contains("machine-required:$");
        }
        byte[][] invalid =
        [
            CliMachineFixture.Mutate(root => root["diagnosticsTotal"] = 1),
            CliMachineFixture.Mutate(root => root["diagnosticsOmitted"] = -1),
            CliMachineFixture.Mutate(root => root["diagnosticsTotal"] = 4097),
            CliMachineFixture.Mutate(root => root["coverage"]!["coveredCount"] = -1),
            CliMachineFixture.Mutate(root => root["coverage"]!["missingCount"] = "1"),
            CliMachineFixture.Mutate(root => root["coverage"]!["detailDigest"] = new string('a', 64)),
            CliMachineFixture.Mutate(root => root["detailDigest"] = "missing"),
            CliMachineFixture.Mutate(root => root["coverage"]!["coveredKeys"] = new JsonArray("service.name")),
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["coverage"] = root["coverage"]!.DeepClone()),
            CliMachineFixture.Mutate(root => root["artifacts"]![0]!["readiness"] = root["readiness"]!.DeepClone())
        ];
        foreach (byte[] vector in invalid)
            await Assert.That(CliMachineContractVerifier.Validate(vector).Count).IsGreaterThan(0);
    }

    [Test]
    public async Task MachineVerifierRejectsLifecycleAndReadinessContradictions()
    {
        byte[][] invalid =
        [
            CliMachineFixture.Mutate(root => root["completion"] = "cancelled"),
            CliMachineFixture.Mutate(root => root["completion"] = "failed"),
            CliMachineFixture.Mutate(root => root["preparation"] = "accepted"),
            CliMachineFixture.Mutate(root => root["targetAcceptance"] = "accepted"),
            CliMachineFixture.Mutate(root => root["delivery"] = "delivered"),
            CliMachineFixture.Mutate(root => root["cleanup"] = "success"),
            CliMachineFixture.Mutate(root => root["readiness"]!["state"] = "incomplete"),
            CliMachineFixture.Mutate(root => root["readiness"]!["state"] = "blocked"),
            CliMachineFixture.Mutate(root => root["readiness"]!["blockedCount"] = 1),
            CliMachineFixture.Mutate(root => root["readiness"]!["missingCount"] = -1),
            CliMachineFixture.Mutate(root => { root["readiness"]!["state"] = "unassessed"; root["readiness"]!["missingCount"] = 1; })
        ];
        foreach (byte[] vector in invalid)
            await Assert.That(CliMachineContractVerifier.Validate(vector).Count).IsGreaterThan(0);

        byte[] cancelled = CliMachineFixture.Mutate(root =>
        {
            root["status"] = "cancelled"; root["exitCategory"] = "cancelled"; root["exitCode"] = 130;
            root["completion"] = "cancelled"; root["preparation"] = null;
            root["readiness"]!["state"] = "unassessed";
        });
        await Assert.That(CliMachineContractVerifier.Validate(cancelled)).IsEmpty();
        byte[] preparedButNotAccepted = CliMachineFixture.Mutate(root =>
        {
            root["preparation"] = "ready";
            root["readiness"]!["state"] = "incomplete";
            root["readiness"]!["missingCount"] = 1;
        });
        await Assert.That(CliMachineContractVerifier.Validate(preparedButNotAccepted)).IsEmpty();
    }

    [Test]
    public async Task MachineVerifierAcceptsRfc6901PointersAndLocatedDiagnosticsButRejectsMalformedOnes()
    {
        foreach (string path in new[] { "", "/", "/fields/0/name", "/a~1b/~0", "/unicode/é" })
        {
            byte[] located = CliMachineFixture.Mutate(root =>
            {
                root["diagnosticsTotal"] = 1;
                root["diagnostics"] = new JsonArray(new JsonObject
                {
                    ["code"] = "invalid-artifact",
                    ["path"] = path,
                    ["severity"] = "error",
                    ["line"] = 1,
                    ["column"] = 1,
                    ["byteOffset"] = 0
                });
            });
            await Assert.That(CliMachineContractVerifier.Validate(located)).IsEmpty();
        }
        foreach (string path in new[] { "$.input", "input", "/bad~2escape", "/bad~", "/" + new string('x', 256) })
        {
            byte[] malformed = CliMachineFixture.Mutate(root =>
            {
                root["diagnosticsTotal"] = 1;
                root["diagnostics"] = new JsonArray(new JsonObject { ["code"] = "invalid", ["path"] = path, ["severity"] = "error" });
            });
            await Assert.That(CliMachineContractVerifier.Validate(malformed)).Contains("machine-diagnostic-shape");
        }
        foreach (string name in new[] { "line", "column", "byteOffset" })
        {
            byte[] malformed = CliMachineFixture.Mutate(root =>
            {
                root["diagnosticsTotal"] = 1;
                root["diagnostics"] = new JsonArray(new JsonObject
                { ["code"] = "invalid", ["path"] = "", ["severity"] = "error", [name] = -1 });
            });
            await Assert.That(CliMachineContractVerifier.Validate(malformed)).Contains("machine-diagnostic-location");
        }
        byte[] nullPath = CliMachineFixture.Mutate(root =>
        {
            root["diagnosticsTotal"] = 1;
            root["diagnostics"] = new JsonArray(new JsonObject { ["code"] = "invalid", ["path"] = null, ["severity"] = "error" });
        });
        await Assert.That(CliMachineContractVerifier.Validate(nullPath)).Contains("machine-diagnostic-shape");
    }

    [Test]
    public async Task MachineVerifierRejectsDetailPageBoundsDigestAndPayloadBreakers()
    {
        await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root => AddCoverageDetail(root)))).IsEmpty();
        Action<JsonObject>[] mutations =
        [
            detail => detail["offset"] = -1,
            detail => detail["offset"] = 4097,
            detail => detail["limit"] = 0,
            detail => detail["limit"] = 33,
            detail => detail["total"] = 4097,
            detail => detail["digest"] = new string('a', 64),
            detail => detail["kind"] = "answers",
            detail => detail["coverage"]![0]!["state"] = "ready",
            detail => detail["coverage"]![0]!["id"] = new string('x', 129),
            detail => detail["coverage"]![0]!["id"] = "é",
            detail => detail["coverage"]![0]!["value"] = "present",
            detail => detail["offset"] = 1,
            detail => detail["diagnostics"] = new JsonArray(new JsonObject
                { ["code"] = "invalid", ["path"] = "", ["severity"] = "error" })
        ];
        foreach (Action<JsonObject> mutation in mutations)
        {
            byte[] vector = CliMachineFixture.Mutate(root => mutation(AddCoverageDetail(root)));
            await Assert.That(CliMachineContractVerifier.Validate(vector).Count).IsGreaterThan(0);
        }
    }

    [Test]
    public async Task MachineVerifierEnforcesSixteenInlineDiagnosticsAndSharedDetailByteBudget()
    {
        JsonObject Diagnostic(int pathLength = 0) => new()
        {
            ["code"] = "invalid-artifact",
            ["path"] = pathLength == 0 ? "" : "/" + new string('é', pathLength - 1),
            ["severity"] = "error"
        };
        byte[] bounded = CliMachineFixture.Mutate(root =>
        {
            root["diagnosticsTotal"] = 32;
            root["diagnosticsOmitted"] = 16;
            root["diagnostics"] = new JsonArray(Enumerable.Range(start: 0, count: 16).Select(_ => (JsonNode)Diagnostic()).ToArray());
            root["detail"] = new JsonObject
            {
                ["kind"] = "diagnostics",
                ["offset"] = 0,
                ["limit"] = 32,
                ["total"] = 32,
                ["retainedCount"] = 32,
                ["returnedCount"] = 32,
                ["nextOffset"] = null,
                ["terminal"] = true,
                ["digest"] = root["detailDigest"]!.DeepClone(),
                ["findings"] = new JsonArray(),
                ["coverage"] = new JsonArray(),
                ["diagnostics"] = new JsonArray(Enumerable.Range(start: 0, count: 32).Select(_ => (JsonNode)Diagnostic()).ToArray())
            };
        });
        await Assert.That(CliMachineContractVerifier.Validate(bounded)).IsEmpty();
        byte[] inlineOverflow = CliMachineFixture.Mutate(root =>
        {
            root["diagnosticsTotal"] = 17;
            root["diagnostics"] = new JsonArray(Enumerable.Range(start: 0, count: 17).Select(_ => (JsonNode)Diagnostic()).ToArray());
        });
        await Assert.That(CliMachineContractVerifier.Validate(inlineOverflow)).Contains("machine-diagnostic-count");
        JsonObject oversized = JsonNode.Parse(bounded)!.AsObject();
        oversized["detail"]!["diagnostics"] = new JsonArray(Enumerable.Range(start: 0, count: 32).Select(_ => (JsonNode)Diagnostic(256)).ToArray());
        byte[] detailOverflow = System.Text.Encoding.UTF8.GetBytes(oversized.ToJsonString() + "\n");
        await Assert.That(CliMachineContractVerifier.Validate(detailOverflow)).Contains("machine-detail-bounds");
        await Assert.That(CliMachineContractVerifier.Validate([.. bounded, .. new byte[65_536]])).Contains("machine-framing");
    }

    private static JsonObject AddCoverageDetail(JsonObject root)
    {
        var detail = new JsonObject
        {
            ["kind"] = "coverage",
            ["offset"] = 0,
            ["limit"] = 16,
            ["total"] = root["coverage"]!["coveredCount"]!.GetValue<int>() + root["coverage"]!["missingCount"]!.GetValue<int>(),
            ["retainedCount"] = 1,
            ["returnedCount"] = 1,
            ["nextOffset"] = null,
            ["terminal"] = true,
            ["digest"] = root["detailDigest"]!.DeepClone(),
            ["findings"] = new JsonArray(),
            ["diagnostics"] = new JsonArray(),
            ["coverage"] = new JsonArray(CoverageEntry("service.name"))
        };
        root["detail"] = detail;
        return detail;
    }

    private static JsonObject CoverageEntry(string id) => new() { ["id"] = id, ["state"] = "covered" };

    [Test]
    public async Task IndependentAssessmentVerifierRejectsAuthorityInventoryAndProgressContradictions()
    {
        JsonObject root = JsonNode.Parse(CliMachineFixture.GoodFixture())!.AsObject();
        root["invocation"]!["operation"] = "compare";
        root["status"] = "validation";
        root["exitCategory"] = "validation";
        root["exitCode"] = 2;
        root["preparation"] = "not-evaluated";
        root["readiness"]!["state"] = "unassessed";
        root["artifacts"] = new JsonArray();
        root["assessment"] = new JsonObject
        {
            ["definitionDigest"] = new string('a', 64),
            ["artifactId"] = "config",
            ["compatibility"] = "changes-required",
            ["coverage"] = "incomplete",
            ["inventory"] = "stopped",
            ["autofill"] = "ineligible",
            ["retainedCount"] = 3000
        };
        root["detail"] = new JsonObject
        {
            ["kind"] = "findings",
            ["offset"] = 2998,
            ["limit"] = 32,
            ["retainedCount"] = 3000,
            ["returnedCount"] = 1,
            ["nextOffset"] = 2999,
            ["terminal"] = false,
            ["digest"] = root["detailDigest"]!.DeepClone(),
            ["diagnostics"] = new JsonArray(),
            ["coverage"] = new JsonArray(),
            ["findings"] = new JsonArray(new JsonObject
            {
                ["classification"] = "unrecognized-input",
                ["code"] = "input-unrecognized",
                ["source"] = new JsonObject { ["ordinals"] = new JsonArray(2998) }
            })
        };
        byte[] Encode(JsonObject value) => System.Text.Encoding.UTF8.GetBytes(value.ToJsonString() + "\n");
        await Assert.That(CliMachineContractVerifier.Validate(Encode(root))).IsEmpty();
        foreach (Action<JsonObject> mutate in new Action<JsonObject>[]
        {
            value => value.Remove("assessment"),
            value => value["assessment"]!["total"] = 3000,
            value => value["assessment"]!["retainedCount"] = 4097,
            value => value["assessment"]!["compatibility"] = "compatible",
            value => value["completion"] = "failed",
            value => value["preparation"] = "ready",
            value => value["targetAcceptance"] = "accepted",
            value => value["detail"]!["nextOffset"] = 3030,
            value => value["detail"]!["returnedCount"] = 32,
            value => value["detail"]!["terminal"] = true,
            value => value["detail"]!["total"] = 3000,
            value => value["detail"]!["findings"] = new JsonArray(),
            value => value["detail"]!["findings"]![0]!["value"] = "private",
            value => value["detail"]!["findings"]![0]!["source"]!["key"] = "private",
            value => value["detail"]!["findings"]![0]!["correction"] = new JsonObject(),
            value => value["detail"]!["findings"]![0]!["source"]!["ordinals"] = new JsonArray(4096)
        })
        {
            JsonObject broken = root.DeepClone().AsObject();
            mutate(broken);
            await Assert.That(CliMachineContractVerifier.Validate(Encode(broken)).Count).IsGreaterThan(0);
        }
    }
}
