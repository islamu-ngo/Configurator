namespace Configurator.Core.Tests;

using System.Reflection;
using System.Reflection.Emit;

internal sealed record SyntheticNamespaceCanaries
{
    public required Assembly Assembly { get; init; }
    public required Type ApprovedIo { get; init; }
    public required Type ChildNamespaceIo { get; init; }
    public required Type RootNamespaceIo { get; init; }
    public required Type PublicIo { get; init; }
    public required Type Network { get; init; }
}

internal sealed record SyntheticYamlCanaries(
    Assembly Assembly, Type Approved, Type ConstructorAndLocal, Type[] Forbidden);

internal static class SyntheticVerifierFactory
{
    private const string CompositionNamespace = "Configurator.Core.Composition";

    internal static (Type Ambient, Type Mutable, Type Diagnostic) CreateContractCanaries()
    {
        ModuleBuilder module = CreateModule();
        return (
            DefineCall(module, "SyntheticAmbientFixture", typeof(DateTime).GetProperty(nameof(DateTime.UtcNow))!.GetMethod!),
            DefinePublicProperty(module, typeName: "SyntheticMutableFixture", propertyName: "Items", typeof(List<string>)),
            DefinePublicProperty(module, typeName: "SyntheticLeakingDiagnostic", propertyName: "SuppliedValue", typeof(string)));
    }

    internal static SyntheticNamespaceCanaries CreateNamespaceCanaries()
    {
        ModuleBuilder module = CreateModule();
        Type approved = DefineCall(module, $"{CompositionNamespace}.ApprovedIo",
            typeof(Path).GetMethod(nameof(Path.GetTempPath), Type.EmptyTypes)!);
        Type child = DefineCall(module, $"{CompositionNamespace}.Child.DeniedIo",
            typeof(Path).GetMethod(nameof(Path.GetTempPath), Type.EmptyTypes)!);
        Type root = DefineCall(module, "Configurator.Core.DeniedIo",
            typeof(Path).GetMethod(nameof(Path.GetTempPath), Type.EmptyTypes)!);
        Type publicIo = DefinePublicParameter(
            module, $"{CompositionNamespace}.PublicIo", typeof(Stream));
        Type network = DefineCall(module, $"{CompositionNamespace}.Network",
            typeof(System.Net.Dns).GetMethod(nameof(System.Net.Dns.GetHostName), Type.EmptyTypes)!);
        return new SyntheticNamespaceCanaries
        {
            Assembly = module.Assembly,
            ApprovedIo = approved,
            ChildNamespaceIo = child,
            RootNamespaceIo = root,
            PublicIo = publicIo,
            Network = network
        };
    }

    internal static SyntheticYamlCanaries CreateYamlCanaries()
    {
        ModuleBuilder module = CreateModule();
        Type parser = DefineDependency(module, "YamlDotNet.Core.Parser");
        Type scalar = DefineDependency(module, "YamlDotNet.Core.Events.Scalar");
        Type approved = DefineFields(
            module, $"{CompositionNamespace}.ApprovedYaml", [parser, scalar]);

        string[] roles =
        [
            "YamlDotNet.Serialization.DeserializerBuilder",
            "YamlDotNet.Serialization.SerializerBuilder",
            "YamlDotNet.Core.Emitter",
            "YamlDotNet.Serialization.NamingConventions.CamelCaseNamingConvention",
            "YamlDotNet.Serialization.ObjectFactories.DefaultObjectFactory",
            "YamlDotNet.Serialization.TypeInspectors.ReadablePropertiesTypeInspector",
            "YamlDotNet.Serialization.TypeDiscriminators.TypeDiscriminator",
            "YamlDotNet.Remote.IncludeResolver",
            "YamlDotNet.Dynamic.PolymorphicType"
        ];
        var forbidden = new List<Type>(roles.Length + 1);
        for (int index = 0; index < roles.Length; index++)
        {
            Type dependency = DefineDependency(module, roles[index]);
            forbidden.Add(DefineFields(
                module, $"{CompositionNamespace}.ForbiddenYamlRole{index}", [dependency]));
        }
        Type constructorDependency = DefineDependency(
            module, "YamlDotNet.Serialization.ConstructorOnlyRole");
        Type constructorAndLocal = DefineConstructorAndLocal(
            module, $"{CompositionNamespace}.ConstructorAndLocalYamlRole", constructorDependency);
        forbidden.Add(constructorAndLocal);
        return new SyntheticYamlCanaries(
            module.Assembly, Approved: approved, ConstructorAndLocal: constructorAndLocal, forbidden.ToArray());
    }

    private static ModuleBuilder CreateModule()
    {
        var name = new AssemblyName($"SetupCoreVerifierCanaries.{Guid.NewGuid():N}");
        return AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run)
            .DefineDynamicModule(name.Name!);
    }

    private static Type DefineDependency(ModuleBuilder module, string fullName)
    {
        TypeBuilder builder = module.DefineType(
            fullName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        builder.DefineDefaultConstructor(MethodAttributes.Public);
        return builder.CreateType()!;
    }

    private static Type DefineFields(ModuleBuilder module, string fullName, Type[] dependencies)
    {
        TypeBuilder builder = module.DefineType(
            fullName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        for (int index = 0; index < dependencies.Length; index++)
            builder.DefineField($"_dependency{index}", dependencies[index], FieldAttributes.Private);
        return builder.CreateType()!;
    }

    private static Type DefineCall(ModuleBuilder module, string fullName, MethodInfo called)
    {
        TypeBuilder builder = module.DefineType(
            fullName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        MethodBuilder method = builder.DefineMethod(
            "Call", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Call, called);
        if (called.ReturnType != typeof(void))
            il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        return builder.CreateType()!;
    }

    private static Type DefinePublicProperty(ModuleBuilder module, string typeName, string propertyName, Type propertyType)
    {
        TypeBuilder builder = module.DefineType(typeName, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        PropertyBuilder property = builder.DefineProperty(propertyName, PropertyAttributes.None, propertyType, Type.EmptyTypes);
        property.SetGetMethod(builder.DefineMethod("get_" + propertyName,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract | MethodAttributes.SpecialName,
            propertyType, Type.EmptyTypes));
        return builder.CreateType()!;
    }

    private static Type DefinePublicParameter(ModuleBuilder module, string fullName, Type dependency)
    {
        TypeBuilder builder = module.DefineType(
            fullName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        MethodBuilder method = builder.DefineMethod(
            "Use", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [dependency]);
        method.GetILGenerator().Emit(OpCodes.Ret);
        return builder.CreateType()!;
    }

    private static Type DefineConstructorAndLocal(
        ModuleBuilder module, string fullName, Type dependency)
    {
        TypeBuilder builder = module.DefineType(
            fullName, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        MethodBuilder method = builder.DefineMethod(
            "Construct", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        ILGenerator il = method.GetILGenerator();
        LocalBuilder local = il.DeclareLocal(dependency);
        il.Emit(OpCodes.Newobj, dependency.GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Stloc, local);
        il.Emit(OpCodes.Ret);
        return builder.CreateType()!;
    }
}
