namespace Configurator.Core.Tests;

using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Configurator.Core;
using Configurator.Core.Dotenv;

[Category("Architecture")]
internal sealed class CoreArchitectureTests
{
    private static readonly Assembly ProductAssembly = typeof(ArtifactDigest).Assembly;

    [Test]
    public async Task CompiledVerifierRejectsNativeImportsInsideComposition()
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Configurator.SyntheticNativeBoundary"), AssemblyBuilderAccess.Run);
        TypeBuilder type = assembly.DefineDynamicModule("main").DefineType(
            "Configurator.Core.Composition.NativeCanary", TypeAttributes.NotPublic);
        type.DefinePInvokeMethod(name: "ReadNative", dllName: "libc", entryName: "getpid",
            MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            CallingConventions.Standard, typeof(int), Type.EmptyTypes,
            System.Runtime.InteropServices.CallingConvention.Cdecl,
            System.Runtime.InteropServices.CharSet.Ansi);
        Type compiled = type.CreateType()!;
        await Assert.That(SetupCoreAssemblyVerifier.VerifyTypes([compiled], assembly))
            .IsNotEmpty();
    }

    [Test]
    public async Task ProductAssemblyKeepsApprovedDependenciesAndBoundedCryptoAuthority()
    {
        string[] violations = SetupCoreAssemblyVerifier.VerifyAssembly(ProductAssembly);

        await Assert.That(violations).IsEmpty()
            .Because(string.Join("; ", violations));
    }

    [Test]
    public async Task CompiledVerifierRejectsExplicitThreadReadsInsideIterators()
    {
        static IEnumerable<int> Pure() { yield return 1; }
        static IEnumerable<int> Ambient() { yield return System.Environment.CurrentManagedThreadId; }

        string[] pure = SetupCoreAssemblyVerifier.VerifyTypes([Pure().GetType()]);
        string[] ambient = SetupCoreAssemblyVerifier.VerifyTypes([Ambient().GetType()]);
        await Assert.That(pure).IsEmpty();
        await Assert.That(ambient).HasSingleItem();
        await Assert.That(ambient[0]).Contains(nameof(System.Environment.CurrentManagedThreadId));
    }

    [Test]
    public async Task PublicFailureConstructorsCannotForwardRawMessagesOrCauses()
    {
        var unbounded = ProductAssembly.GetExportedTypes()
            .Where(type => type.IsSubclassOf(typeof(Exception)))
            .SelectMany(type => type.GetConstructors())
            .Where(constructor => constructor.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(string)
                || typeof(Exception).IsAssignableFrom(parameter.ParameterType)))
            .Select(constructor => constructor.DeclaringType!.FullName)
            .ToArray();

        await Assert.That(unbounded).IsEmpty();
    }

    [Test]
    public async Task ProfileContractsCannotAcquireNativeIoOrTargetApplyAuthority()
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Configurator.SyntheticProfileBoundary"), AssemblyBuilderAccess.Run);
        TypeBuilder type = assembly.DefineDynamicModule("main").DefineType(
            "Configurator.Core.Profiles.SyntheticProfileBoundary", TypeAttributes.Public);
        type.DefinePInvokeMethod(name: "ReadNative", dllName: "libc", entryName: "getpid",
            MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            CallingConventions.Standard, typeof(int), Type.EmptyTypes,
            System.Runtime.InteropServices.CallingConvention.Cdecl,
            System.Runtime.InteropServices.CharSet.Ansi);
        MethodBuilder apply = type.DefineMethod("ApplyAsync", MethodAttributes.Public | MethodAttributes.Static,
            typeof(void), Type.EmptyTypes);
        apply.GetILGenerator().Emit(OpCodes.Ret);
        Type compiled = type.CreateType()!;

        string[] native = SetupCoreAssemblyVerifier.VerifyTypes([compiled], assembly);
        string[] authority = SetupCoreAssemblyVerifier.VerifyOfflinePortabilityClosure([compiled]);

        await Assert.That(native).IsEquivalentTo(new[] { $"native import {compiled.FullName}.ReadNative" });
        await Assert.That(authority).IsEquivalentTo(new[] { $"offline authority method {compiled.FullName}.ApplyAsync" });
    }

    [Test]
    public async Task DefinitionClosureHasNoHostIoOrLiveTargetCapability()
    {
        string[] violations = SetupCoreAssemblyVerifier.VerifyOfflinePortabilityClosure(ProductAssembly);

        await Assert.That(violations).IsEmpty()
            .Because(string.Join("; ", violations));
    }

    [Test]
    public async Task OfflineClosureAllowsOnlyTheDeclaredDialectDataContract()
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Configurator.SyntheticDialectBoundary"), AssemblyBuilderAccess.Run);
        TypeBuilder contract = assembly.DefineDynamicModule("main").DefineType(
            "Configurator.Core.Definitions.SyntheticDialectBoundary", TypeAttributes.Public | TypeAttributes.Abstract);
        const MethodAttributes methods = MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual;
        contract.DefineMethod("Dialect", methods, typeof(EnvironmentDestinationDialect), Type.EmptyTypes);
        contract.DefineMethod("OptionalDialect", methods, typeof(EnvironmentDestinationDialect?), Type.EmptyTypes);
        contract.DefineMethod("UseDocument", methods, typeof(void), [typeof(DotenvDocument)]);
        Type compiled = contract.CreateType()!;

        string[] violations = SetupCoreAssemblyVerifier.VerifyOfflinePortabilityClosure([compiled]);
        await Assert.That(violations).HasSingleItem();
        await Assert.That(violations[0]).Contains(".UseDocument");
    }

    [Test]
    public async Task CoreHasNeitherEventAssemblyDependencyNorLiveAuthority()
    {
        string[] eventReferences = ProductAssembly.GetReferencedAssemblies()
            .Where(reference => reference.Name!.StartsWith("Event.", StringComparison.Ordinal)
                || reference.Name.StartsWith("Explore.", StringComparison.Ordinal))
            .Select(reference => reference.Name!).ToArray();
        string[] leakedCoreAuthority = ProductAssembly.GetExportedTypes()
            .Where(type => type.Namespace?.Contains(
                "SetupLive", StringComparison.Ordinal) == true)
            .Select(type => type.FullName!)
            .ToArray();

        await Assert.That(eventReferences).IsEmpty();
        await Assert.That(leakedCoreAuthority).IsEmpty()
            .Because("Setup Core remains offline and cannot own live authority: "
                + string.Join(", ", leakedCoreAuthority));
    }

    [Test]
    public async Task CompiledVerifierRejectsAmbientCallsMutableCollectionsAndLeakingDiagnostics()
    {
        var canaries = SyntheticVerifierFactory.CreateContractCanaries();
        string[] ambient = SetupCoreAssemblyVerifier.VerifyTypes([canaries.Ambient]);
        string[] mutable = SetupCoreAssemblyVerifier.VerifyTypes([canaries.Mutable]);
        string[] leaking = SetupCoreAssemblyVerifier.VerifyTypes([canaries.Diagnostic]);

        await Assert.That(ambient.Any(item => item.Contains("UtcNow", StringComparison.Ordinal))).IsTrue();
        await Assert.That(mutable.Any(item => item.Contains("mutable collection", StringComparison.Ordinal))).IsTrue();
        await Assert.That(leaking.Any(item => item.Contains("diagnostic field", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task CompiledVerifierAllowsOnlyExactAssemblyNamespaceAndInternalIoRoles()
    {
        string[] assemblyViolations = SetupCoreAssemblyVerifier.VerifyAssemblyReferences(
        [
            new AssemblyName("System.Runtime"),
            new AssemblyName("netstandard"),
            new AssemblyName("YamlDotNet"),
            new AssemblyName("BouncyCastle.Cryptography"),
            new AssemblyName("Unapproved.Dependency")
        ]);
        SyntheticNamespaceCanaries canaries = SyntheticVerifierFactory.CreateNamespaceCanaries();
        string[] exact = SetupCoreAssemblyVerifier.VerifyTypes(
            [canaries.ApprovedIo], canaries.Assembly);
        string[] denied = SetupCoreAssemblyVerifier.VerifyTypes(
            [canaries.ChildNamespaceIo, canaries.RootNamespaceIo,
                canaries.PublicIo, canaries.Network], canaries.Assembly);

        await Assert.That(assemblyViolations).HasSingleItem();
        await Assert.That(assemblyViolations[0]).Contains("Unapproved.Dependency");
        await Assert.That(exact.Any(item => item.Contains("ambient call", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.ChildNamespaceIo.FullName!, StringComparison.Ordinal)
            && item.Contains("namespace", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.ChildNamespaceIo.FullName!, StringComparison.Ordinal)
            && item.Contains("ambient call", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.RootNamespaceIo.FullName!, StringComparison.Ordinal)
            && item.Contains("ambient call", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.PublicIo.FullName!, StringComparison.Ordinal)
            && item.Contains("public method dependency", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.Network.FullName!, StringComparison.Ordinal)
            && item.Contains("ambient call", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task CompiledVerifierAllowsParserEventsAndRejectsEveryForbiddenYamlRole()
    {
        SyntheticYamlCanaries canaries = SyntheticVerifierFactory.CreateYamlCanaries();
        string[] approved = SetupCoreAssemblyVerifier.VerifyTypes(
            [canaries.Approved], canaries.Assembly);
        string[] denied = SetupCoreAssemblyVerifier.VerifyTypes(
            canaries.Forbidden, canaries.Assembly);

        await Assert.That(approved).IsEmpty().Because(string.Join("; ", approved));
        foreach (Type forbidden in canaries.Forbidden)
            await Assert.That(denied.Any(item =>
                item.Contains(forbidden.FullName!, StringComparison.Ordinal)
                && item.Contains("forbidden yaml role", StringComparison.Ordinal))).IsTrue();
        await Assert.That(denied.Any(item =>
            item.Contains(canaries.ConstructorAndLocal.FullName!, StringComparison.Ordinal)
            && item.Contains("forbidden yaml role", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task DigestEqualityAndFormattingAreCultureIndependentAndRepeatable()
    {
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string cultureName in new[] { "tr-TR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
                ArtifactDigest computed = ArtifactDigest.Compute("abc"u8);
                ArtifactDigest parsed = ArtifactDigest.Parse(expected.ToUpperInvariant());
                await Assert.That(computed.ToString()).IsEqualTo(expected);
                await Assert.That(parsed).IsEqualTo(computed);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

}
