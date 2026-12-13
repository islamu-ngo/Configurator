using System.Xml.Linq;

namespace Configurator.BuildCapture;

/// <summary>The two pinned data-only reader contracts shared by admission and SDK-free receipt verification.</summary>
internal sealed class PinnedJsonProfile
{
    private PinnedJsonProfile() { }
    internal string Name { get; private init; } = "";
    internal string Recipe { get; private init; } = "";
    internal string RecipeHash { get; private init; } = "";
    internal string GroupHash { get; private init; } = "";
    internal string[] Outputs { get; private init; } = [];
    internal const string Factory = "JsonToItemsTaskFactory.JsonToItemsTaskFactory";
    internal const string RuntimeType = Factory + "+JsonToItemsTask";
    internal const string AdapterFactory = "Configurator.BuildCapture.ReadWasmPropsCaptureFactory";
    internal const string AdapterTask = "Configurator.BuildCapture.ReadWasmPropsCaptureTask";
    internal const string Event = "Configurator.ReadWasmProps.Capture";
    internal const string Assembly = "sdk/packs/Microsoft.NET.Runtime.MonoTargets.Sdk/10.0.15/tasks/net10.0/MonoTargetsTasks.dll";
    internal const string AssemblyHash = "1b0f12c5506b95357e45e17ed383f185a58b09c096d4676a3c12cf6f178dcb4d";
    internal const string Body = "pinned-json-reader-10.0.404";
    internal const string ToolsetRecipe = "artifacts/capture-task-overrides/ReadWasmProps.overridetasks";
    internal static IReadOnlyList<PinnedJsonProfile> Readers { get; } =
    [
        new()
        {
            Name = "ReadWasmProps",
            Recipe = "sdk/packs/Microsoft.NET.Runtime.WebAssembly.Sdk/10.0.15/Sdk/WasmApp.Common.targets",
            RecipeHash = "c92ba321b041e8cf155e7a58fc7875cc6b4d8c94147600c74db63c1335d32b97",
            GroupHash = "69a09ff309c1996612b7f4c7809415507b18b019a15473f51afd6ce04eed651a",
            Outputs = ["EmccDefaultExportedFunctions", "EmccDefaultExportedRuntimeMethods",
                "EmccProperties", "PropertiesThatTriggerRelinking", "WasmOptConfigurationFlags"]
        },
        new()
        {
            Name = "MonoRuntimeComponentManifestReadTask",
            Recipe = "sdk/packs/Microsoft.NET.Runtime.MonoTargets.Sdk/10.0.15/Sdk/MonoTargetsTasks.props",
            RecipeHash = "0ce5e66221163e6140e65a1f2ea3eeba90151c916a1f44592cdcec02b3520f82",
            GroupHash = "0a258a9bf239abf61c09d8d958525da9676179c688d41f31f0133ee504c82e26",
            Outputs = ["_MonoRuntimeAvailableComponents", "_MonoRuntimeComponentLinking",
                "_MonoRuntimeComponentSharedLibExt", "_MonoRuntimeComponentStaticLibExt"]
        }
    ];
    internal static PinnedJsonProfile? Find(string name) => Readers.SingleOrDefault(reader => reader.Name == name);
    internal static readonly string[] HostProperties = ["ConfiguratorCaptureSession", "ConfiguratorCaptureTool",
        "ConfiguratorCaptureOverrides", "CustomAfterMicrosoftCommonProps", "CustomBeforeMicrosoftCommonTargets"];
    internal TaskContract Contract(string assembly) => new(Name: Name, Type: AdapterTask, Assembly: assembly,
        Outputs.Select(name => new TaskParameterContract(Name: name, Type: "Microsoft.Build.Framework.ITaskItem[]", Output: true))
            .Append(new(Name: "JsonFilePath", Type: "System.String", Output: false)).OrderBy(value => value.Name, StringComparer.Ordinal).ToArray());
    internal static XElement OverrideProject(string tool) => new("Project",
        new XElement("PropertyGroup", new XElement("ConfiguratorCaptureBindingsLoaded", "true")),
        Readers.Select(reader => new XElement("UsingTask", new XAttribute("TaskName", reader.Name), new XAttribute("TaskFactory", AdapterFactory),
            new XAttribute("AssemblyFile", tool), new XAttribute("Override", "true"), new XElement("Task", Body))));
    internal static XElement ToolsetOverrideProject(string tool) => new("Project",
        OverrideProject(tool).Elements("UsingTask"));
}
