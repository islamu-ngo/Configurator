using System.Text.Json;
using System.Text.Json.Nodes;

namespace Configurator.Cli.Tests;

internal sealed partial class CliContractTests
{
    [Test]
    public async Task ActualCommandGrammarRejectsAliasesUnknownDuplicateMixedAndMissingOptions()
    {
        string[][] rejected =
        [
            ["manifest", "create", "--machine"],
            ["tenant-package", "validate", "--machine"],
            ["portability", "export-operator-identity", "--machine"],
            ["legal", "preview", "--machine"],
            ["catalog", "list", "--machine"],
            ["tui", "--machine"],
            ["artifact", "show", "--machine"],
            ["doctor", "--machine", "--text"],
            ["doctor", "--machine", "--machine"],
            ["doctor", "--machine", "--unknown"],
            ["doctor", "--machine", "tail"],
            ["catalogue", "list", "--machine"],
            ["catalogue", "show", "--definition", "definition.json", "--dry-run", "--machine"],
            ["artifact", "diff", "--definition", "definition.json", "--artifact", "config", "--input", "answers.json", "--machine"],
            ["artifact", "validate", "--definition", "-", "--artifact", "config", "--input", "answers.json", "--machine"],
            ["artifact", "diff", "--definition", "definition.json", "--artifact", "config", "--input", "-", "--baseline", "-", "--machine"],
            ["artifact", "bundle-check", "--definition", "definition.json", "--artifacts", "config,yaml", "--input", "answers.json", "--machine"]
        ];
        foreach (string[] arguments in rejected)
        {
            var io = new CliFixture();
            await Assert.That(await io.RunAsync(arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Usage);
            await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
            await Assert.That(io.StandardError).IsEmpty();
        }
    }

    [Test]
    public async Task MachineHelpVerifierRejectsOpenUntypedOversizedAndMisidentifiedPayloads()
    {
        byte[] rootHelp = CliMachineFixture.Mutate(AddRootHelp);
        await Assert.That(CliMachineContractVerifier.Validate(rootHelp)).IsEmpty();
        Action<JsonObject>[] mutations =
        [
            root => root.Remove("help"),
            root => root["help"] = null,
            root => root["help"]!["body"] = "human help",
            root => root["help"]!["scope"] = "unknown",
            root => root["help"]!["commandPath"] = new JsonArray("artifact"),
            root => root["help"]!["commands"] = new JsonArray(),
            root => root["help"]!["commands"]!.AsArray().Add("cli"),
            root => root["help"]!["commands"]!.AsArray().Add("doctor"),
            root => root["help"]!["commands"] = new JsonArray(Enumerable.Range(start: 0, count: 33).Select(_ => (JsonNode?)JsonValue.Create("doctor")).ToArray()),
            root => root["help"]!["options"] = new JsonArray(new JsonObject
                { ["name"] = "--machine", ["requiresValue"] = false, ["repeatable"] = false }),
            root => root["invocation"]!["commandFamily"] = "doctor"
        ];
        foreach (Action<JsonObject> mutation in mutations)
            await Assert.That(CliMachineContractVerifier.Validate(CliMachineFixture.Mutate(root =>
            {
                AddRootHelp(root);
                mutation(root);
            })).Count).IsGreaterThan(0);

        Action<JsonObject>[] optionMutations =
        [
            option => option.Remove("requiresValue"),
            option => option["requiresValue"] = "false",
            option => option["repeatable"] = 0,
            option => option["name"] = "--" + new string('x', 63),
            option => option["name"] = "--help\n",
            option => option["value"] = "private-answer-marker"
        ];
        foreach (Action<JsonObject> mutation in optionMutations)
        {
            byte[] malformed = CliMachineFixture.Mutate(root =>
            {
                AddRootHelp(root);
                root["invocation"]!["commandFamily"] = "doctor";
                root["invocation"]!["operation"] = "doctor";
                root["help"]!["scope"] = "leaf";
                root["help"]!["commandPath"] = new JsonArray("doctor");
                root["help"]!["commands"] = new JsonArray();
                var option = new JsonObject { ["name"] = "--help", ["requiresValue"] = false, ["repeatable"] = false };
                mutation(option);
                root["help"]!["options"] = new JsonArray(option);
            });
            await Assert.That(CliMachineContractVerifier.Validate(malformed).Count).IsGreaterThan(0);
        }
    }

    [Test]
    public async Task SchemaHelpContractRejectsUntypedOptionsAndUnboundedPayloads()
    {
        JsonObject untyped = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        untyped["$defs"]!["helpOption"]!["properties"]!["requiresValue"]!["type"] = "string";
        await Assert.That(CliMachineSchema.InspectSchema(untyped)).Contains("schema-help-contract");
        JsonObject unbounded = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        unbounded["$defs"]!["help"]!["properties"]!["options"]!["maxItems"] = 65;
        await Assert.That(CliMachineSchema.InspectSchema(unbounded)).Contains("schema-help-contract");
        JsonObject open = CliMachineSchema.ParseSchema(CliCommandSchemaMetadata.GenerateSchema());
        open["$defs"]!["help"]!["additionalProperties"] = true;
        await Assert.That(CliMachineSchema.InspectSchema(open).Count).IsGreaterThan(0);
    }

    private static void AddRootHelp(JsonObject root)
    {
        root["invocation"] = new JsonObject { ["commandFamily"] = "cli", ["operation"] = "help", ["mode"] = "machine" };
        root["preparation"] = null;
        root["artifacts"] = new JsonArray();
        root["coverage"]!["coveredCount"] = 0;
        root["help"] = new JsonObject
        {
            ["scope"] = "root",
            ["commandPath"] = new JsonArray(),
            ["commands"] = new JsonArray("info", "schema", "catalogue", "artifact", "definition", "secret", "doctor", "profile"),
            ["options"] = new JsonArray()
        };
    }

    [Test]
    public async Task MachineHelpDescribesRootBranchAndLeafWithoutReadingOrPublishingInputs()
    {
        (string[] Arguments, string Family, string Operation, string Scope, string[] Path, string[] Commands)[] cases =
        [
            (["--help", "--machine"], "cli", "help", "root", [], ["info", "schema", "catalogue", "artifact", "definition", "secret", "doctor", "profile"]),
            (["artifact", "--help", "--machine"], "artifact", "help", "branch", ["artifact"],
                ["create", "validate", "diff", "coverage", "import", "check-existing", "compare", "prefill", "bundle-check", "bundle-create"]),
            (["artifact", "bundle-create", "--help", "--machine"], "artifact", "bundle-create", "leaf", ["artifact", "bundle-create"], [])
        ];
        foreach (var item in cases)
        {
            var io = new CliFixture();
            string[] originalFiles = io.Files.Keys.ToArray();
            await Assert.That(await io.RunAsync(item.Arguments).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
            using JsonDocument response = JsonDocument.Parse(io.StandardOutput);
            JsonElement root = response.RootElement;
            await Assert.That(root.GetProperty("invocation").GetProperty("commandFamily").GetString()).IsEqualTo(item.Family);
            await Assert.That(root.GetProperty("invocation").GetProperty("operation").GetString()).IsEqualTo(item.Operation);
            JsonElement help = root.GetProperty("help");
            await Assert.That(help.GetProperty("scope").GetString()).IsEqualTo(item.Scope);
            await Assert.That(help.GetProperty("commandPath").EnumerateArray().Select(value => value.GetString()!))
                .IsEquivalentTo(item.Path);
            await Assert.That(help.GetProperty("commands").EnumerateArray().Select(value => value.GetString()!))
                .IsEquivalentTo(item.Commands);
            if (item.Scope == "leaf")
            {
                JsonElement artifact = help.GetProperty("options").EnumerateArray()
                    .Single(option => option.GetProperty("name").GetString() == "--artifact");
                await Assert.That(artifact.GetProperty("requiresValue").GetBoolean()).IsTrue();
                await Assert.That(artifact.GetProperty("repeatable").GetBoolean()).IsTrue();
                JsonElement machine = help.GetProperty("options").EnumerateArray()
                    .Single(option => option.GetProperty("name").GetString() == "--machine");
                await Assert.That(machine.GetProperty("requiresValue").GetBoolean()).IsFalse();
                await Assert.That(machine.GetProperty("repeatable").GetBoolean()).IsFalse();
            }
            await Assert.That(root.GetProperty("artifacts").GetArrayLength()).IsEqualTo(0);
            await Assert.That(io.MaximumRead).IsEqualTo(0);
            await Assert.That(io.Files.Keys).IsEquivalentTo(originalFiles);
            await Assert.That(io.StandardError).IsEmpty();
            await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
        }
    }

    [Test]
    public async Task EveryPublicLeafHasBoundedTypedMachineHelpWithItsActualRoute()
    {
        foreach (var family in CliContractSpecification.Operations)
            foreach (string operation in family.Value)
            {
                var io = new CliFixture();
                string[] path = family.Key is "doctor" or "info" ? [family.Key] : [family.Key, operation];
                await Assert.That(await io.RunAsync([.. path, "--help", "--machine"]).ConfigureAwait(continueOnCapturedContext: true))
                    .IsEqualTo(CliExitCode.Success);
                using JsonDocument response = JsonDocument.Parse(io.StandardOutput);
                JsonElement root = response.RootElement;
                await Assert.That(root.GetProperty("invocation").GetProperty("commandFamily").GetString()).IsEqualTo(family.Key);
                await Assert.That(root.GetProperty("invocation").GetProperty("operation").GetString()).IsEqualTo(operation);
                JsonElement help = root.GetProperty("help");
                await Assert.That(help.GetProperty("scope").GetString()).IsEqualTo("leaf");
                await Assert.That(help.GetProperty("commandPath").EnumerateArray().Select(value => value.GetString()!))
                    .IsEquivalentTo(path);
                await Assert.That(help.GetProperty("options").GetArrayLength()).IsGreaterThan(0);
                await Assert.That(help.GetProperty("options").GetArrayLength()).IsLessThanOrEqualTo(64);
                await Assert.That(help.GetProperty("commands").GetArrayLength()).IsEqualTo(0);
                await Assert.That(io.StandardOutput.Length).IsLessThanOrEqualTo(65_536);
                await Assert.That(io.MaximumRead).IsEqualTo(0);
                await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
            }
    }

    [Test]
    public async Task HelpBypassesInputsButStillHasOneMachineEnvelope()
    {
        foreach (var family in CliCommandSchemaMetadata.Commands)
            foreach (var operation in family.Operations)
            {
                var io = new CliFixture();
                string[] args = family.Name is "doctor" or "info"
                    ? [family.Name, "--help", "--machine"] : [family.Name, operation.Name, "--help", "--machine"];
                await Assert.That(await io.RunAsync(args).ConfigureAwait(continueOnCapturedContext: true)).IsEqualTo(CliExitCode.Success);
                await Assert.That(CliMachineContractVerifier.Validate(io.StandardOutput)).IsEmpty();
            }
    }
}
