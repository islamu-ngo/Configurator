using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Artifacts;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

namespace Configurator.Core.Tests.Definitions;

internal sealed class PreparationDefinitionAdmissionTests
{
    static PreparationDefinition Local(ReadOnlyMemory<byte> bytes) => DefinitionCodec.AdmitLoweredJson(bytes);
    static byte[] Bytes(JsonNode n) => JsonSerializer.SerializeToUtf8Bytes(n);
    static void Ok(bool ok, string name) { if (!ok) throw new InvalidOperationException(name); Console.WriteLine("PASS " + name); }
    static void Reject(string code, Action action) { try { action(); } catch (DefinitionException e) when (e.Code == code) { Console.WriteLine("REJECT " + code); return; } throw new InvalidOperationException("expected " + code); }
    static JsonObject Sem(JsonObject packed) { var s = new JsonObject(); foreach (var k in new[] { "locales", "configuration", "artifacts", "presentation", "localization", "deployment" }) if (packed.ContainsKey(k)) s[k] = packed[k]!.DeepClone(); return s; }
    [Test]
    public async Task PackedAndLocalAdmissionHaveIdenticalPreparationButDifferentAuthority()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory); while (dir != null && !File.Exists(Path.Combine(path1: dir.FullName, path2: "Configurator.slnx"))) dir = dir.Parent; var root = dir!.FullName; var sample = root + "/examples/minimal-self-hosted/";
        var source = await File.ReadAllBytesAsync(root + "/store/minimal-self-hosted/minimal-self-hosted-1.0.json").ConfigureAwait(continueOnCapturedContext: false);
        var bytes = DefinitionSourceCodec.ParseJson(source).CanonicalBytes.ToArray(); var packed = DefinitionCodec.ParseJson(bytes);
        var doc = JsonNode.Parse(bytes)!.AsObject(); var sem = Sem(doc); var local = Local(Bytes(sem));
        Ok(packed.CanonicalBytes.Span.SequenceEqual(bytes) && packed.Digest.Value == "e0cd96889fd4d72edd9cb22f9af3f4f1bc436ec2a7fb9ad5fe8a7015a8ed70f2", "unchanged canonical Store bytes");
        var authored = DefinitionAuthoringCompiler.Compile(DefinitionAuthoringCodec.ParseYaml(await File.ReadAllBytesAsync(sample + "configurator.yaml").ConfigureAwait(continueOnCapturedContext: false)));
        var runtime = DefinitionCodec.ParseJson(await File.ReadAllBytesAsync(sample + "setup-definition.json").ConfigureAwait(continueOnCapturedContext: false));
        Ok(runtime.CanonicalBytes.Span.SequenceEqual(authored.CanonicalBytes.Span), "authoring lowers to checked-in current runtime bytes");
        Ok(packed.Preparation.RequiredCapabilities.SequenceEqual(local.RequiredCapabilities) && local.RequiredCapabilities.Count > 0, "capabilities derived identically, not caller supplied");
        var answers = AnswerSnapshotCodec.ParseJson(await File.ReadAllBytesAsync(sample + "answers/complete.json").ConfigureAwait(continueOnCapturedContext: false));
        var empty = new AnswerSnapshot(0, new Dictionary<string, JsonElement>());
        foreach (var a in new[] { empty, answers })
        {
            var x = DefinitionValidator.Validate(packed.Preparation, a); var y = DefinitionValidator.Validate(local, a);
            Ok(x.IsReady == y.IsReady && x.IsReady == ReferenceEquals(objA: a, objB: answers) && x.Diagnostics.Select(d => (d.FieldId, d.Code)).SequenceEqual(y.Diagnostics.Select(d => (d.FieldId, d.Code))), "validation parity ready=" + x.IsReady + " findings=" + x.Diagnostics.Count);
        }
        using var bundle = await DefinitionPreparationSession.PrepareActiveAsync(local, answers).ConfigureAwait(continueOnCapturedContext: false); using var release = await DefinitionPreparationSession.PrepareActiveAsync(packed.Preparation, answers).ConfigureAwait(continueOnCapturedContext: false);
        Ok(bundle.Succeeded && release.Succeeded && bundle.Artifacts.Count >= 2 && bundle.Artifacts.Count == release.Artifacts.Count && bundle.Artifacts.Zip(release.Artifacts).All(p => p.First.Bytes.Span.SequenceEqual(p.Second.Bytes.Span)), "exact output parity artifacts=" + bundle.Artifacts.Count);
        Ok(bundle.Artifacts[0].IsFromSamePreparation(bundle.Artifacts[1]) && !bundle.Artifacts[0].IsFromSamePreparation(release.Artifacts[0]), "same batch admitted; equal bytes from separate batch rejected");
        var artifact = bundle.Artifacts.First(it => it.ArtifactId == "environment");
        using (var report = DefinitionImport.Inspect(packed, artifact.ArtifactId, artifact.Bytes, answers))
        {
            Ok(report.Report.DefinitionDigest == packed.Digest.ToString(), "detached import report bound to actual envelope");
            var a = report.AssessAutofill(empty); var b = DefinitionImport.Assess(local, artifact.ArtifactId, artifact.Bytes, empty);
            Ok(a.Code == b.Code && a.Succeeded == b.Succeeded, "packed assessment and local adoption agree");
        }
        using var draft = await DefinitionPreparationSession.PrepareActiveDraftAsync(local, answers).ConfigureAwait(continueOnCapturedContext: false); Ok(draft.Succeeded && draft.IsDraftMode, "neutral active draft");
        Ok(new DefinitionRegistry(new[] { packed }).Resolve(packed.FamilyId).Digest == packed.Digest, "packed registry positive");
        Reject("member-unsupported", () => Local(bytes));
        var claimed = sem.DeepClone().AsObject(); claimed["requiredCapabilities"] = new JsonArray(); Reject("member-unsupported", () => Local(Bytes(claimed)));
        var wrong = doc.DeepClone().AsObject(); wrong["requiredCapabilities"] = new JsonArray(); Reject("capabilities-invalid", () => DefinitionCodec.ParseJson(Bytes(wrong)));
        var bad = doc.DeepClone().AsObject(); bad["artifacts"] = new JsonArray(); Reject("artifact-limit", () => DefinitionCodec.ParseJson(Bytes(bad))); Reject("artifact-limit", () => Local(Bytes(Sem(bad))));
        var id = doc.DeepClone().AsObject(); id["familyId"] = Guid.Empty; Reject("identity-invalid", () => DefinitionCodec.ParseJson(Bytes(id)));
    }
}
