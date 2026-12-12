using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Definitions;
using Configurator.Core.Definitions.Authoring;

if (args.Length == 0)
{
    Console.Write(DefinitionSchema.Generate());
    return 0;
}
if (args is ["--write-examples"] or ["--renew-example-families"] or ["--check-examples"])
{
    var prepared = new List<(string Source, string Runtime, byte[] Bytes, Definition Definition)>();
    foreach ((string source, string runtime) in new[]
    {
        ("examples/minimal-self-hosted/configurator.yaml", "examples/minimal-self-hosted/setup-definition.json"),
        ("examples/grafana-13.2.2/configurator.yaml", "examples/grafana-13.2.2/setup-definition.json"),
        ("examples/islamu-event/configurator.json", "examples/islamu-event/definition.json"),
        ("examples/secret-generation/configurator.yaml", "examples/secret-generation/setup-definition.json")
    })
    {
        byte[] bytes = File.ReadAllBytes(source);
        bool yaml = source.EndsWith(".yaml", StringComparison.Ordinal);
        if (args[0] == "--renew-example-families")
        {
            bytes = DefinitionAuthoringIdentityEditor.Fork(bytes, yaml, Guid.NewGuid());
        }
        Definition definition = yaml ? DefinitionSourceCodec.ParseYaml(bytes) : DefinitionSourceCodec.ParseJson(bytes);
        prepared.Add((source, runtime, bytes, definition));
    }
    foreach (var example in prepared)
    {
        if (args[0] == "--check-examples")
        {
            if (!File.ReadAllBytes(example.Runtime).AsSpan().SequenceEqual(example.Definition.CanonicalBytes.Span))
            {
                Console.Error.WriteLine($"Example runtime is stale: {example.Runtime}");
                return 1;
            }
            continue;
        }
        if (args[0] == "--renew-example-families") File.WriteAllBytes(example.Source, example.Bytes);
        File.WriteAllBytes(example.Runtime, example.Definition.CanonicalBytes.ToArray());
        Console.WriteLine($"{example.Source}: family={example.Definition.FamilyId:D}; revision={example.Definition.Revision}; digest={example.Definition.Digest.Value}");
    }
    if (args[0] == "--check-examples") Console.WriteLine($"Example source/runtime agreement: {prepared.Count}/{prepared.Count}.");
    return 0;
}
if (args is ["--write"] or ["--check"])
{
    bool write = args[0] == "--write";
    bool matches = true;
    (string Path, string Content)[] schemas =
    [
        ("schemas/setup-definition.schema.json", DefinitionSchema.Generate()),
        ("schemas/configurator-authoring.schema.json", DefinitionAuthoringSchema.Generate()),
        ("schemas/configurator-answers.schema.json", DefinitionSchema.GenerateAnswers()),
        ("schemas/configurator-fixtures.schema.json", DefinitionFixtureSchema.Generate())
    ];
    foreach ((string schemaPath, string content) in schemas)
    {
        if (write) File.WriteAllText(path: schemaPath, contents: content);
        else matches &= File.Exists(schemaPath) && File.ReadAllText(schemaPath) == content;
    }
    string status = write ? "generated" : matches ? "current" : "missing or stale";
    Console.WriteLine($"Definition schemas {status} ({schemas.Length} checked).");
    return matches ? 0 : 1;
}
Console.Error.WriteLine("Usage: Configurator.DefinitionSchemaGenerator [--write|--check|--write-examples|--renew-example-families|--check-examples]");
return 2;
