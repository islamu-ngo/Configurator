#:property RestorePackagesWithLockFile=false
#:property NuGetLockFilePath=obj/Configurator.PublicApiInventory/packages.lock.json
#:property PublishAot=false
#:property AssemblyName=Configurator.PublicApiInventory

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

const int combinedBudget = 400;

if (args is not ["--write"] and not ["--check"])
{
    Console.Error.WriteLine("Usage (from the repository root): dotnet run --file eng/configurator/GeneratePublicApiInventory.cs -- (--write|--check)");
    return 64;
}

if (!File.Exists("Configurator.slnx"))
{
    Console.Error.WriteLine("Run from the Configurator repository root after building Core, Presentation, Catalog.Embedded and Artifacts in Release.");
    return 1;
}

var inventories = new List<(string LogPath, string[] Names)>();
string[] owners = ["Configurator.Core", "Configurator.Presentation", "Configurator.Catalog.Embedded", "Configurator.Artifacts"];
foreach (string owner in owners)
{
    string ownerPath = Path.Combine("src", owner);
    string assemblyPath = Path.Combine(ownerPath, "bin", "Release", "net10.0", owner + ".dll");
    try
    {
        string[] names = ReadPublicTypeNames(assemblyPath, owner);
        Console.WriteLine($"{owner}: {names.Length} public types");
        inventories.Add((Path.Combine(ownerPath, "PublicAPI.Unshipped.txt"), names));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException)
    {
        Console.Error.WriteLine($"Cannot read the expected Release assembly '{assemblyPath}' ({error.GetType().Name}). Build {owner} in Release.");
    }
}

if (inventories.Count != owners.Length)
    return 1;

int total = inventories.Sum(inventory => inventory.Names.Length);
Console.WriteLine($"Combined: {total} public types (budget: {combinedBudget})");
bool current = total <= combinedBudget;
if (!current)
    Console.Error.WriteLine($"Combined public-type budget exceeded by {total - combinedBudget}.");

if (args is ["--write"] && !current)
    return 1;

foreach (var (logPath, names) in inventories)
{
    string expected = names.Length == 0 ? "" : string.Join('\n', names) + '\n';
    try
    {
        if (args is ["--write"])
        {
            File.WriteAllText(logPath, expected);
        }
        else if (!string.Equals(File.ReadAllText(logPath).ReplaceLineEndings("\n"), expected, StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Stale public-type inventory '{logPath}'. Review the Release surface and run --write.");
            current = false;
        }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Cannot {(args is ["--write"] ? "write" : "read")} public-type inventory '{logPath}' ({error.GetType().Name}).");
        current = false;
    }
}

return current ? 0 : 1;

static string[] ReadPublicTypeNames(string assemblyPath, string owner)
{
    using var stream = File.OpenRead(assemblyPath);
    using var pe = new PEReader(stream);
    if (!pe.HasMetadata)
        throw new BadImageFormatException();

    MetadataReader metadata = pe.GetMetadataReader();
    if (!metadata.IsAssembly || !metadata.StringComparer.Equals(metadata.GetAssemblyDefinition().Name, owner))
        throw new BadImageFormatException();

    // Count definitions owned by this assembly, not forwarders or dependency types.
    return metadata.TypeDefinitions.Select(handle => PublicName(metadata, handle))
        .OfType<string>()
        .Order(StringComparer.Ordinal)
        .ToArray();
}

static string? PublicName(MetadataReader metadata, TypeDefinitionHandle handle)
{
    TypeDefinition type = metadata.GetTypeDefinition(handle);
    string name = metadata.GetString(type.Name);
    switch (type.Attributes & TypeAttributes.VisibilityMask)
    {
        case TypeAttributes.Public:
            return type.Namespace.IsNil ? name : $"{metadata.GetString(type.Namespace)}.{name}";
        case TypeAttributes.NestedPublic:
            string? enclosing = PublicName(metadata, type.GetDeclaringType());
            return enclosing is null ? null : $"{enclosing}+{name}";
        default:
            return null;
    }
}
