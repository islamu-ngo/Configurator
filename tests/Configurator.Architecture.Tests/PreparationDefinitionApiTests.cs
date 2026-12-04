using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Configurator.Architecture.Tests;

public sealed class PreparationDefinitionApiTests
{
    const string Core = "Configurator.Core", P = "Configurator.Presentation", B = "Configurator.Browser";
    const string D = Core + ":Configurator.Core.Definitions.Definition", M = Core + ":Configurator.Core.Definitions.PreparationDefinition";
    sealed class Assertion(string message) : Exception(message);
    sealed record Method(string Name, string Return, string[] Args);
    sealed record Type(TypeAttributes Flags, Method[] Members, string[] Fields);
    readonly Dictionary<string, Type> types = new();
    static void Check(bool ok, string message) { if (!ok) throw new Assertion(message); }
    static string Key(string assembly, string name) => assembly + ":" + assembly + "." + name;
    Method[] Methods(string type, string name) => types.TryGetValue(type, out var t) ? t.Members.Where(m => m.Name == name).ToArray() : [];
    bool Has(string type, string name, Func<Method, bool> test) => Methods(type, name).Any(test);
    void Read(string path, string assembly)
    {
        using var stream = File.OpenRead(path); using var pe = new PEReader(stream); var r = pe.GetMetadataReader();
        if (r.GetString(r.GetAssemblyDefinition().Name) != assembly) throw new InvalidDataException("wrong assembly; expected " + assembly);
        var names = new Names(assembly);
        foreach (var h in r.TypeDefinitions)
        {
            var t = r.GetTypeDefinition(h); if ((t.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public) continue;
            var methods = new List<Method>(); foreach (var mh in t.GetMethods())
            {
                var m = r.GetMethodDefinition(mh); if ((m.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public) continue;
                var sig = m.DecodeSignature(names, 0); methods.Add(new(r.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray()));
            }
            var fields = t.GetFields().Select(r.GetFieldDefinition).Where(f => (f.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Public).Select(f => f.DecodeSignature(names, 0)).ToArray();
            types.Add(names.GetTypeFromDefinition(r, h, 0), new(t.Attributes, methods.ToArray(), fields));
        }
        Console.WriteLine($"READ {assembly} MVID={r.GetGuid(r.GetModuleDefinition().Mvid)}");
    }
    [Test]
    public void CompiledBoundary()
    {
        string output = AppContext.BaseDirectory;
        string configuration = new DirectoryInfo(output).Parent!.Name;
        Read(Path.Combine(output, Core + ".dll"), Core);
        Read(Path.Combine(output, P + ".dll"), P);
        Read(Path.Combine(ReleaseTestPaths.Root, "src", B, "bin", configuration, "net10.0", B + ".dll"), B);
        string registry = Key(Core, "Definitions.DefinitionRegistry"), form = Key(P, "DefinitionFormModel"), store = Key(P, "Store.DefinitionStoreIndexParser"), history = Key(B, "Services.BrowserDefinitionRegistry");
        // Permanent setup anchors; these are independent of whether the seam exists.
        if (!Has(D, "get_FamilyId", m => m.Return.EndsWith(":System.Guid", StringComparison.Ordinal)) || !Has(form, "get_InputRevision", m => m.Return == "Int64") || !Has(history, "Admit", m => m.Args.SequenceEqual(new[] { D }))) throw new InvalidDataException("expected product anchors missing");
        Console.WriteLine("CONTROL Definition.FamilyId:Guid; DefinitionFormModel.InputRevision:Int64; BrowserDefinitionRegistry.Admit(Definition)");
        Check(types.TryGetValue(M, out var prep) && prep.Flags.HasFlag(TypeAttributes.Sealed) && !prep.Flags.HasFlag(TypeAttributes.Abstract), "missing public sealed Configurator.Core.Definitions.PreparationDefinition");
        Check(Has(D, "get_Preparation", m => m.Return == M), "Definition.Preparation must return admitted preparation");
        foreach (string n in "Configuration SourceMap Fields Artifacts Presentation Deployment Locales RequiredCapabilities OutputReach".Split()) Check(Methods(D, "get_" + n).Length == 0 && Methods(M, "get_" + n).Length == 1, "semantic member ownership: " + n);
        foreach (string n in "FamilyId Revision Digest Publisher Project Title CanonicalBytes Document ApplicationVersions EntryPoints ApplicationId".Split()) Check(Methods(M, "get_" + n).Length == 0, "release metadata on preparation: " + n);
        Check(prep!.Fields.Length == 0 && prep.Members.All(m => allowedMembers.Any(n => m.Name == "get_" + n)), "unexpected preparation public surface");
        Check(Methods(M, ".ctor").Length == 0, "preparation must be admitted");
        foreach (var (type, names) in new[] { ("Artifacts.DefinitionPreparationSession", "PrepareAsync PrepareActiveAsync PrepareActiveDraftAsync"), ("Artifacts.DefinitionArtifactComposer", "Compose"), ("Artifacts.DefinitionBundleComposer", "Compose ComposeActive"), ("Artifacts.DefinitionDraftArtifactComposer", "Compose ComposeBundle ComposeActiveBundle"), ("Definitions.DefinitionValidator", "Validate ValidateDraft") }) foreach (var n in names.Split()) Neutral(Key(Core, type), n);
        foreach (var n in new[] { "CaptureEditableScope", "GetCapability", "CanImport", "Assess", "Conflict" }) Neutral(Key(Core, "Definitions.DefinitionImport"), n);
        foreach (var n in new[] { "Inspect", "InspectAsync" }) Check(Methods(Key(Core, "Definitions.DefinitionImport"), n).All(m => m.Args.FirstOrDefault() == D) && Methods(Key(Core, "Definitions.DefinitionImport"), n).Length != 0, "packed import inspection");
        foreach (var n in new[] { "DefinitionDigest", "DefinitionRevision" }) Check(Methods(Key(Core, "Artifacts.DefinitionArtifact"), "get_" + n).Length == 0, "packed artifact evidence on neutral bytes");
        { Neutral(form, ".ctor"); Neutral(Key(P, "DefinitionPresentationOperation"), ".ctor"); }
        Check(Has(registry, ".ctor", m => m.Args.Any(x => x.Contains("<" + D + ">"))), "registry no longer requires packed input");
        Check(Has(Key(Core, "Profiles.DefinitionSchemaDiff"), "Compare", m => m.Args.SequenceEqual(new[] { D, D })), "profile comparison widened");
        Check(Has(store, "MatchesDefinition", m => m.Args.LastOrDefault() == D), "Store parity no longer binds Definition");
        foreach (var (k, t) in types.Where(kv => kv.Key == registry || kv.Key == history || kv.Key.Contains(".Profiles.") || kv.Key.Contains(".Store.") || kv.Key.Contains("Signature") || kv.Key.Contains("DefinitionRegistry") || kv.Key.Contains("DefinitionRevisionComparison")))
            Check(!t.Members.Any(m => m.Args.Any(x => x.Contains(M))) && !t.Fields.Any(x => x.Contains(M)), "durable route accepts preparation: " + k);

    }
    // Only the model parameter changes. No extra argument for an identity tuple, origin provider, label or signer.
    static readonly string[] allowedMembers = ["Configuration", "SourceMap", "Fields", "Artifacts", "Presentation", "Deployment", "Locales", "RequiredCapabilities", "Localization", "OutputReach"];
    static readonly HashSet<string> expected = new(StringComparer.Ordinal){
        "Configurator.Core:Configurator.Core.Definitions.DefinitionImport|CaptureEditableScope|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionImport|GetCapability|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionImport|CanImport|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionImport|Assess|String;System.Runtime:System.ReadOnlyMemory`1<Byte>;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Collections.Generic.IReadOnlySet`1<String>",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionImport|Conflict|Configurator.Core:Configurator.Core.Definitions.DefinitionPath;Int64",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionSecretOperations|Resolve|System.Runtime:System.Collections.Generic.IEnumerable`1<Configurator.Core:Configurator.Core.Definitions.DefinitionPath>;Configurator.Core:Configurator.Core.Definitions.DefinitionValidationResult;Configurator.Core:Configurator.Core.Definitions.DefinitionPath;Configurator.Core:Configurator.Core.Definitions.DefinitionLocationSegment[]&",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionValidator|Validate|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Definitions.DefinitionValidator|ValidateDraft|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionArtifactComposer|Compose|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionBundleComposer|Compose|System.Runtime:System.Collections.Generic.IEnumerable`1<String>;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionBundleComposer|ComposeActive|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionDraftArtifactComposer|Compose|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionDraftArtifactComposer|ComposeBundle|System.Runtime:System.Collections.Generic.IEnumerable`1<String>;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionDraftArtifactComposer|ComposeActiveBundle|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionPreparationSession|PrepareAsync|System.Runtime:System.Collections.Generic.IEnumerable`1<String>;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;Boolean;System.Runtime:System.Func`2<System.Runtime:System.Threading.CancellationToken,System.Runtime:System.Threading.Tasks.ValueTask>;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionPreparationSession|PrepareActiveAsync|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Func`2<System.Runtime:System.Threading.CancellationToken,System.Runtime:System.Threading.Tasks.ValueTask>;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Core:Configurator.Core.Artifacts.DefinitionPreparationSession|PrepareActiveDraftAsync|Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;System.Runtime:System.Func`2<System.Runtime:System.Threading.CancellationToken,System.Runtime:System.Threading.Tasks.ValueTask>;System.Runtime:System.Threading.CancellationToken",
        "Configurator.Presentation:Configurator.Presentation.DefinitionFormModel|.ctor|Configurator.Presentation:Configurator.Presentation.DefinitionSessionPrivacy;System.Runtime:System.Collections.Generic.IReadOnlySet`1<String>;Configurator.Presentation:Configurator.Presentation.DefinitionEditorVisibilityPolicy",
        "Configurator.Presentation:Configurator.Presentation.DefinitionPresentationOperation|.ctor|String;Configurator.Core:Configurator.Core.Definitions.AnswerSnapshot;Boolean",
    };
    void Neutral(string type, string method) { var all = Methods(type, method); Check(all.Length > 0 && all.All(m => m.Args.FirstOrDefault() == M && expected.Contains(type + "|" + method + "|" + string.Join(";", m.Args.Skip(1)))), type + "." + method + " must take PreparationDefinition, no packed overload"); }
    sealed class Names(string assembly) : ISignatureTypeProvider<string, int>
    {
        public string GetArrayType(string t, ArrayShape s) => t + "[,]"; public string GetSZArrayType(string t) => t + "[]";
        public string GetByReferenceType(string t) => t + "&"; public string GetPointerType(string t) => t + "*";
        public string GetPinnedType(string t) => t; public string GetModifiedType(string m, string t, bool req) => t;
        public string GetGenericInstantiation(string t, ImmutableArray<string> a) => t + "<" + string.Join(",", a) + ">";
        public string GetGenericMethodParameter(int c, int i) => "!!" + i; public string GetGenericTypeParameter(int c, int i) => "!" + i;
        public string GetFunctionPointerType(MethodSignature<string> s) => s.ReturnType + "(" + string.Join(",", s.ParameterTypes) + ")";
        public string GetPrimitiveType(PrimitiveTypeCode t) => t.ToString();
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) { var t = r.GetTypeDefinition(h); return assembly + ":" + r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) { var t = r.GetTypeReference(h); var scope = t.ResolutionScope; return (scope.Kind == HandleKind.AssemblyReference ? r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) : assembly) + ":" + r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
        public string GetTypeFromSpecification(MetadataReader r, int c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    }
}
