using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Configurator.Architecture.Tests;

[Category("Packaging")]
internal sealed class NativeBundleMembershipTests
{
    [Test]
    [Arguments("cli", "islamu-configurator", "Configurator.Cli.dll")]
    [Arguments("terminal", "islamu-configurator-terminal", "Configurator.Terminal.dll")]
    [Arguments("desktop", "islamu-configurator-desktop", "Configurator.Desktop.dll")]
    public async Task NativeBundleContainsOnlyItsIntendedWorkspaceDependencies(string surface, string executable, string entryPoint)
    {
        string directory = Path.Combine(path1: ReleaseTestPaths.PackageRoot, path2: surface, path3: "linux-x64");
        using FileStream bundle = File.OpenRead(Path.Combine(path1: directory, path2: executable));
        HashSet<string> assemblies = ReadAssemblyNames(bundle);
        await Assert.That(assemblies).Contains(entryPoint);
        await Assert.That(assemblies).Contains("Configurator.Core.dll");
        await Assert.That(assemblies.Contains("Configurator.Presentation.dll")).IsEqualTo(surface != "cli");
        await Assert.That(assemblies.Contains("Configurator.Catalog.Embedded.dll")).IsEqualTo(surface == "desktop");
        if (surface == "cli") await Assert.That(assemblies).DoesNotContain("CommunityToolkit.Mvvm.dll");
    }

    // The .NET apphost marker locates the manifest even when a signature follows it.
    // https://github.com/dotnet/designs/blob/main/accepted/2020/single-file/bundler.md
    private static long FindHeaderOffsetField(FileStream bundle)
    {
        ReadOnlySpan<byte> marker = Convert.FromHexString("8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE");
        byte[] block = new byte[64 * 1024];
        while (true)
        {
            long start = bundle.Position;
            int read = bundle.ReadAtLeast(block, block.Length, throwOnEndOfStream: false);
            int index = block.AsSpan(start: 0, length: read).IndexOf(marker);
            if (index >= 0) return start + index - sizeof(long);
            if (read < block.Length) throw new InvalidDataException("Missing .NET bundle marker.");
            bundle.Position -= marker.Length - 1;
        }
    }

    private static HashSet<string> ReadAssemblyNames(FileStream bundle)
    {
        using var reader = new BinaryReader(bundle);
        bundle.Position = FindHeaderOffsetField(bundle);
        long header = reader.ReadInt64();
        if (header <= bundle.Position || header >= bundle.Length)
            throw new InvalidDataException("Invalid .NET bundle header offset.");
        bundle.Position = header;
        if (reader.ReadUInt32() != 6 || reader.ReadUInt32() != 0)
            throw new InvalidDataException("Expected .NET bundle format 6.0.");
        int count = reader.ReadInt32();
        if (count < 1) throw new InvalidDataException("Empty .NET bundle manifest.");
        _ = reader.ReadString(); // Bundle ID.
        bundle.Position += 5 * sizeof(long); // deps.json and runtimeconfig.json offset/size pairs, then flags.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < count; index++)
        {
            long offset = reader.ReadInt64();
            long size = reader.ReadInt64();
            long compressed = reader.ReadInt64();
            byte type = reader.ReadByte();
            string path = reader.ReadString();
            if (offset < 0 || size < 0 || compressed < 0 || (compressed == 0 ? size : compressed) > header - offset)
                throw new InvalidDataException("Invalid .NET bundle entry bounds.");
            const byte assembly = 1;
            if (type == assembly) names.Add(Path.GetFileName(path));
        }
        return names;
    }
}
