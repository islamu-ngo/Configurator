namespace Configurator.Core.Tests;

using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Configurator.Core;
using Configurator.Core.Dotenv;

internal static class SetupCoreAssemblyVerifier
{
    private const string CompositionNamespace = "Configurator.Core.Composition";

    private static readonly string[] ForbiddenPublicFragments =
    [
        "Password", "Secret", "Pii", "Credential", "ConnectionString",
        "Email", "UserId", "TenantId", "Provider", "DeploymentCoordinate",
        "EnvironmentValue", "LiveAuthority", "Message", "SuppliedValue"
    ];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    private static readonly HashSet<string> ApprovedYamlTypes = new(StringComparer.Ordinal)
    {
        "YamlDotNet.Core.AnchorName",
        "YamlDotNet.Core.IParser",
        "YamlDotNet.Core.Mark",
        "YamlDotNet.Core.Parser",
        "YamlDotNet.Core.ScalarStyle",
        "YamlDotNet.Core.TagDirectiveCollection",
        "YamlDotNet.Core.TagName",
        "YamlDotNet.Core.YamlException",
        "YamlDotNet.Core.Tokens.TagDirective",
        "YamlDotNet.Core.Tokens.VersionDirective"
    };

    internal static string[] VerifyAssembly(Assembly assembly)
    {
        var failures = new List<string>();
        failures.AddRange(VerifyAssemblyReferences(assembly.GetReferencedAssemblies()));
        failures.AddRange(VerifyTypes(assembly.GetTypes(), assembly));
        return failures.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    internal static string[] VerifyAssemblyReferences(IEnumerable<AssemblyName> references) =>
        references.Where(reference => reference.Name is not null
                && !reference.Name.StartsWith("System", StringComparison.Ordinal)
                && reference.Name is not "netstandard" and not "YamlDotNet" and not "BouncyCastle.Cryptography")
            .Select(reference => $"forbidden assembly reference {reference.Name}")
            .ToArray();

    internal static string[] VerifyOfflinePortabilityClosure(Assembly assembly) =>
        VerifyOfflinePortabilityClosure(assembly.GetExportedTypes());

    internal static string[] VerifyOfflinePortabilityClosure(IEnumerable<Type> exportedTypes)
    {
        Type[] types = exportedTypes.Where(type =>
            type.Namespace is "Configurator.Core.Definitions" or "Configurator.Core.Definitions.Authoring"
                or "Configurator.Core.Artifacts" or "Configurator.Core.Profiles").ToArray();
        string[] forbiddenCapabilities =
        [
            "EnvironmentValue", "Credential", "DeploymentCoordinate", "LiveAuthority",
            "ApplyAsync", "PublishAsync", "ScheduleAsync", "Consent", "UserId", "TenantId"
        ];
        var failures = new List<string>();
        if (types.Length == 0) failures.Add("definition-contracts-missing");
        foreach (Type type in types)
        {
            foreach (MethodInfo method in type.GetMethods(
                         BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.Name != "get_RequiresFreshAcceptance"
                    && forbiddenCapabilities.Any(fragment =>
                        method.Name.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
                    failures.Add($"offline authority method {type.FullName}.{method.Name}");
                foreach (Type dependency in method.GetParameters().Select(parameter => parameter.ParameterType)
                             .Append(method.ReturnType))
                    if (dependency != typeof(EnvironmentDestinationDialect) && dependency != typeof(EnvironmentDestinationDialect?)
                        && dependency.FullName?.Contains("Dotenv", StringComparison.OrdinalIgnoreCase) == true)
                        failures.Add($"offline dotenv dependency {type.FullName}.{method.Name}");
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.PropertyType != typeof(EnvironmentDestinationDialect) && property.PropertyType != typeof(EnvironmentDestinationDialect?)
                    && property.PropertyType.FullName?.Contains("Dotenv", StringComparison.OrdinalIgnoreCase) == true)
                    failures.Add($"offline dotenv property {type.FullName}.{property.Name}");
                if (property.Name != "RequiresFreshAcceptance"
                    && forbiddenCapabilities.Any(fragment =>
                        property.Name.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
                    failures.Add($"offline authority property {type.FullName}.{property.Name}");
            }
        }

        return failures.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    internal static string[] VerifyTypes(IEnumerable<Type> types, Assembly? reviewedAssembly = null)
    {
        Type[] closure = types.ToArray();
        reviewedAssembly ??= typeof(ArtifactDigest).Assembly;
        var failures = new List<string>();
        foreach (Type type in closure)
        {
            bool isPublicContract = type.IsPublic || type.IsNestedPublic;
            bool isEnvironmentContract = type.Namespace is "Configurator.Core.Environment" or "Configurator.Core.Dotenv";
            bool isCompositionContract = string.Equals(
                a: type.Namespace, b: CompositionNamespace, StringComparison.Ordinal);
            if (isPublicContract
                && IsReviewedAssembly(candidate: type.Assembly, reviewedAssembly: reviewedAssembly)
                && type.Namespace != "Configurator.Core"
                && !isEnvironmentContract
                && !isCompositionContract
                && type.Namespace is not "Configurator.Core.Definitions" and not "Configurator.Core.Definitions.Authoring"
                    and not "Configurator.Core.Artifacts" and not "Configurator.Core.Secrets"
                    and not "Configurator.Core.Profiles")
                failures.Add($"forbidden public namespace {type.FullName}");

            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                    && !field.IsLiteral
                    && !field.IsInitOnly)
                    failures.Add($"writable static field {type.FullName}.{field.Name}");
            }

            if (isPublicContract && HasForbiddenPublicName(type.Name)
                && !(isEnvironmentContract && IsApprovedEnvironmentName(type.Name))
                && !IsApprovedSecretName(type, type.Name))
                failures.Add($"forbidden public type claim {type.FullName}");

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if ((type == typeof(Configurator.Core.Composition.CompositionException)
                        || type == typeof(Configurator.Core.Definitions.Authoring.AuthoringProjectException)
                        || type == typeof(Configurator.Core.Definitions.DefinitionException)
                        || type == typeof(Configurator.Core.Definitions.Authoring.DefinitionSchemaImportException)
                        || type == typeof(Configurator.Core.Profiles.ProfileException)
                        || type == typeof(Configurator.Core.Profiles.ProfileRecoveryException))
                    && property.DeclaringType == typeof(Exception)) continue;
                if (isPublicContract && IsMutableCollection(property.PropertyType))
                    failures.Add($"mutable collection {type.FullName}.{property.Name}");
                if (isPublicContract && HasForbiddenPublicName(property.Name)
                    && !(isEnvironmentContract && IsApprovedEnvironmentName(property.Name))
                    && !IsApprovedSecretName(type, property.Name))
                    failures.Add($"forbidden public member claim {type.FullName}.{property.Name}");
                if (isPublicContract && IsForbiddenDependency(property.PropertyType))
                    failures.Add($"forbidden public dependency {type.FullName}.{property.Name}");
                if (isPublicContract
                    && type.Name.EndsWith("Diagnostic", StringComparison.Ordinal)
                    && (isEnvironmentContract
                        ? property.Name is not "Code" and not "Path" and not "Key" and not "Category"
                        : type == typeof(Configurator.Core.Definitions.DefinitionDiagnostic)
                            ? property.Name is not "Code" and not "FieldId" and not "RelativePath"
                                && !(property.Name == "Location"
                                    && property.PropertyType == typeof(Configurator.Core.Definitions.DefinitionCorrectionLocation))
                                && !(property.Name == "ConstraintId" && property.PropertyType == typeof(string))
                                && !(property.Name == "Severity"
                                    && property.PropertyType == typeof(Configurator.Core.Definitions.DefinitionDiagnosticSeverity))
                                && !(property.Name == "Targets" && property.PropertyType ==
                                    typeof(IReadOnlyList<Configurator.Core.Definitions.DefinitionCorrectionLocation>))
                            : type == typeof(Configurator.Core.Definitions.Authoring.DefinitionAuthoringDiagnostic)
                                ? !(property.Name == "Code" && property.PropertyType == typeof(string)
                                    || property.Name == "SchemaPath" && property.PropertyType == typeof(string)
                                    || property.Name == "Line" && property.PropertyType == typeof(int?)
                                    || property.Name == "Column" && property.PropertyType == typeof(int?)
                                    || property.Name == "ByteOffset" && property.PropertyType == typeof(long?)
                                    || property.Name == "SourceSpan" && property.PropertyType == typeof(Configurator.Core.Definitions.DefinitionSourceSpan?))
                                : property.Name is not "Code" and not "Path" and not "Severity"))
                    failures.Add($"value-bearing diagnostic field {type.FullName}.{property.Name}");
                if (type == typeof(Configurator.Core.Definitions.DefinitionCorrectionLocation)
                    && !(property.Name == "InputRevision" && property.PropertyType == typeof(long)
                        || property.Name == "Segments" && property.PropertyType ==
                            typeof(IReadOnlyList<Configurator.Core.Definitions.DefinitionLocationSegment>)))
                    failures.Add($"value-bearing correction field {type.FullName}.{property.Name}");
                if (type == typeof(Configurator.Core.Definitions.DefinitionLocationSegment)
                    && !(property.Name == "Kind" && property.PropertyType ==
                            typeof(Configurator.Core.Definitions.DefinitionLocationSegmentKind)
                        || property.Name == "PropertyName" && property.PropertyType == typeof(string)
                        || property.Name == "Index" && property.PropertyType == typeof(int?)))
                    failures.Add($"value-bearing correction segment {type.FullName}.{property.Name}");
            }

            foreach (MethodInfo method in type.GetMethods(
                         BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (isPublicContract
                    && ((HasForbiddenPublicName(method.Name)
                        && !(isEnvironmentContract && IsApprovedEnvironmentName(method.Name))
                        && !IsApprovedSecretName(type, method.Name))
                    || method.GetParameters().Any(parameter =>
                        HasForbiddenPublicName(parameter.Name ?? string.Empty)
                        && !(isEnvironmentContract && IsApprovedEnvironmentName(parameter.Name ?? string.Empty)))))
                    failures.Add($"forbidden public method claim {type.FullName}.{method.Name}");
                if (isPublicContract
                    && (IsForbiddenDependency(method.ReturnType)
                        || method.GetParameters().Any(parameter => IsForbiddenDependency(parameter.ParameterType))))
                    failures.Add($"forbidden public method dependency {type.FullName}.{method.Name}");
            }

            foreach (MethodBase method in ImplementationBodies(type))
            {
                foreach (MethodBase called in CalledMethods(method).Where(IsAmbientCall))
                {
                    if (!IsIteratorBookkeeping(type, method: method, called: called) && !IsApprovedAmbientCall(type, called, reviewedAssembly))
                        failures.Add($"ambient call {type.FullName}.{method.Name} -> {called.DeclaringType?.FullName}.{called.Name}");
                }
            }
            foreach (MethodInfo method in type.GetMethods(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0)
                    failures.Add($"native import {type.FullName}.{method.Name}");
            }

            foreach (Type dependency in ReferencedTypes(type)
                         .SelectMany(TypeClosure)
                         .Where(IsForbiddenYamlRole))
                failures.Add($"forbidden yaml role {type.FullName} -> {dependency.FullName}");
        }

        return failures.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static bool HasForbiddenPublicName(string name) =>
        ForbiddenPublicFragments.Any(fragment =>
            name.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private static bool IsApprovedSecretName(Type owner, string name) => owner.FullName switch
    {
        "Configurator.Core.Definitions.DefinitionNode" => name is "Secret" or "get_Secret",
        "Configurator.Core.Definitions.DefinitionSensitivityPolicy" => name is "ContainsSecret" or "DeclaresSecret",
        "Configurator.Core.Profiles.ProfileSecretCommitment" => name == owner.Name,
        "Configurator.Core.Definitions.DefinitionSecretConstraints" => name == owner.Name,
        "Configurator.Core.Definitions.DefinitionSecretSpecification" => name == owner.Name,
        "Configurator.Core.Definitions.DefinitionSecretAcquisition"
            or "Configurator.Core.Definitions.DefinitionSecretAlgorithm"
            or "Configurator.Core.Definitions.DefinitionSecretCharacterSet"
            or "Configurator.Core.Definitions.DefinitionSecretCurve"
            or "Configurator.Core.Definitions.DefinitionSecretEncoding"
            or "Configurator.Core.Definitions.DefinitionSecretInput"
            or "Configurator.Core.Definitions.DefinitionSecretKind"
            or "Configurator.Core.Definitions.DefinitionSecretOperations"
            or "Configurator.Core.Definitions.DefinitionSecretVocabulary" => name == owner.Name,
        "Configurator.Core.Definitions.DefinitionSecretGeneration" => name == owner.Name || name is "Password" or "get_Password" or "set_Password",
        "Configurator.Core.Secrets.SecretGenerationResult" => name == owner.Name || name is "GeneratedPassword" or "get_GeneratedPassword",
        "Configurator.Core.Secrets.SecretGenerationBounds" => name == owner.Name || name is "IsPasswordBased" or "get_IsPasswordBased" or "set_IsPasswordBased",
        "Configurator.Core.Secrets.SecretGenerationOptions"
            or "Configurator.Core.Secrets.SecretGenerationAssessment"
            or "Configurator.Core.Secrets.SecretGenerator" or "Configurator.Core.Secrets.SecretDerivation"
            or "Configurator.Core.Secrets.SecretKeyMaterial" or "Configurator.Core.Secrets.SecretValue"
            or "Configurator.Core.Secrets.SecretValueValidator" => name == owner.Name,
        _ => false,
    };

    private static bool IsApprovedEnvironmentName(string name) => name is
        "Provider" or "Providers" or "get_Providers"
        or "SecretBindingEnvironmentKeys" or "get_SecretBindingEnvironmentKeys"
        or "secretBindingEnvironmentKeys" or "IsSecret" or "get_IsSecret" or "isSecret"
        or "Value" or "get_Value" or "value" or "CopyValue" or "CopyUtf8Bytes"
        or "ComposeNoSecrets" or "ComposeWithSecrets";

    private static bool IsForbiddenDependency(Type type)
    {
        return TypeClosure(type).Any(static dependency =>
        {
            string typeName = dependency.FullName ?? string.Empty;
            string typeNamespace = dependency.Namespace ?? string.Empty;
            return typeNamespace.StartsWith("System.IO", StringComparison.Ordinal)
                || typeNamespace.StartsWith("System.Net", StringComparison.Ordinal)
                || typeName == "System.Diagnostics.Process"
                || typeName.StartsWith("Microsoft.Extensions", StringComparison.Ordinal)
                || typeName.StartsWith("System.Reflection", StringComparison.Ordinal);
        });
    }

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        if (type.BaseType is not null)
            yield return type.BaseType;
        foreach (Type dependency in type.GetInterfaces())
            yield return dependency;
        foreach (FieldInfo field in type.GetFields(fields))
            yield return field.FieldType;
        foreach (PropertyInfo property in type.GetProperties(fields))
            yield return property.PropertyType;

        foreach (MethodBase method in type.GetMethods(fields).Cast<MethodBase>()
                     .Concat(type.GetConstructors(fields)))
        {
            if (method is MethodInfo methodInfo)
                yield return methodInfo.ReturnType;
            foreach (ParameterInfo parameter in method.GetParameters())
                yield return parameter.ParameterType;
            foreach (LocalVariableInfo local in method.GetMethodBody()?.LocalVariables ?? [])
                yield return local.LocalType;
            foreach (MethodBase called in CalledMethods(method))
            {
                if (called.DeclaringType is not null)
                    yield return called.DeclaringType;
                if (called is MethodInfo calledMethod)
                    yield return calledMethod.ReturnType;
                foreach (ParameterInfo parameter in called.GetParameters())
                    yield return parameter.ParameterType;
            }
        }
    }

    private static IEnumerable<Type> TypeClosure(Type type)
    {
        yield return type;
        if (type.HasElementType && type.GetElementType() is { } element)
        {
            foreach (Type dependency in TypeClosure(element))
                yield return dependency;
        }
        foreach (Type argument in type.IsGenericType ? type.GetGenericArguments() : [])
        {
            foreach (Type dependency in TypeClosure(argument))
                yield return dependency;
        }
    }

    private static bool IsForbiddenYamlRole(Type type)
    {
        string typeNamespace = type.Namespace ?? string.Empty;
        if (!typeNamespace.Equals("YamlDotNet", StringComparison.Ordinal)
            && !typeNamespace.StartsWith("YamlDotNet.", StringComparison.Ordinal))
            return false;
        return typeNamespace != "YamlDotNet.Core.Events"
            && !ApprovedYamlTypes.Contains(type.FullName ?? string.Empty);
    }

    private static bool IsMutableCollection(Type type)
    {
        if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type))
            return false;
        if (type.IsArray || typeof(IList).IsAssignableFrom(type) || typeof(IDictionary).IsAssignableFrom(type))
            return true;
        if (!type.IsGenericType)
            return false;
        Type definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>)
            || definition == typeof(Dictionary<,>)
            || definition == typeof(HashSet<>)
            || definition == typeof(ICollection<>)
            || definition == typeof(IList<>)
            || definition == typeof(IDictionary<,>)
            || definition == typeof(ISet<>);
    }

    private static IEnumerable<MethodBase> ImplementationBodies(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        return type.GetMethods(flags).Cast<MethodBase>()
            .Concat(type.GetConstructors(flags))
            .Where(method => method.GetMethodBody() is not null);
    }

    private static IEnumerable<MethodBase> CalledMethods(MethodBase method)
    {
        byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (int index = 0; index < il.Length;)
        {
            OpCode opCode;
            byte first = il[index++];
            short value = first == 0xfe
                ? (short)(0xfe00 | il[index++])
                : first;
            if (!OpCodesByValue.TryGetValue(value, out opCode))
                yield break;

            int operandStart = index;
            int operandSize = OperandSize(opCode.OperandType, il, operandStart);
            if (opCode.OperandType == OperandType.InlineMethod && operandStart + 4 <= il.Length)
            {
                int token = BitConverter.ToInt32(il, operandStart);
                MethodBase? called = null;
                try
                {
                    called = method.Module.ResolveMethod(
                        token,
                        genericTypeArguments: method.DeclaringType?.GetGenericArguments(),
                        genericMethodArguments: method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (ArgumentException)
                {
                }

                if (called is not null)
                    yield return called;
            }

            index = operandStart + operandSize;
        }
    }

    private static int OperandSize(OperandType operandType, byte[] il, int index) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI
            or OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString
            or OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => 4,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => index + 4 <= il.Length
            ? 4 + BitConverter.ToInt32(il, index) * 4
            : il.Length - index,
        _ => 0
    };

    private static bool IsAmbientCall(MethodBase method)
    {
        Type? owner = method.DeclaringType;
        string ownerName = owner?.FullName ?? string.Empty;
        string ownerNamespace = owner?.Namespace ?? string.Empty;
        return owner == typeof(System.Environment)
            || owner == typeof(Random)
            || owner == typeof(Guid) && method.Name == nameof(Guid.NewGuid)
            || owner == typeof(DateTime) && method.Name is "get_Now" or "get_UtcNow" or "get_Today"
            || owner == typeof(DateTimeOffset) && method.Name is "get_Now" or "get_UtcNow"
            || ownerName == "System.Threading.Thread" && method.Name == "Sleep"
            || ownerName == "System.Threading.Tasks.Task" && method.Name == "Delay"
            || ownerNamespace.StartsWith("System.IO", StringComparison.Ordinal)
            || ownerNamespace.StartsWith("System.Net", StringComparison.Ordinal)
            || ownerNamespace.StartsWith("System.Reflection", StringComparison.Ordinal)
            || owner == typeof(System.Security.Cryptography.RandomNumberGenerator)
            || owner?.IsSubclassOf(typeof(System.Security.Cryptography.RandomNumberGenerator)) == true
            || ownerName == "System.Diagnostics.Process";
    }

    // Roslyn checks whether the calling thread can reuse the enumerator. Authored iterator code runs in MoveNext.
    private static bool IsIteratorBookkeeping(Type type, MethodBase method, MethodBase called) =>
        called.DeclaringType == typeof(System.Environment)
        && called.Name == "get_CurrentManagedThreadId"
        && (method.IsConstructor || method.Name.EndsWith(".GetEnumerator", StringComparison.Ordinal))
        && type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        && typeof(IEnumerator).IsAssignableFrom(type)
        && type.DeclaringType?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Any(owner => owner.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType == type) == true;

    private static bool IsApprovedAmbientCall(Type caller, MethodBase called, Assembly reviewedAssembly)
    {
        if (IsReviewedAssembly(candidate: caller.Assembly, reviewedAssembly: reviewedAssembly)
            && caller == typeof(Configurator.Core.Definitions.Authoring.DefinitionAuthoringIdentityEditor)
            && called.DeclaringType == typeof(StringReader))
            return true;
        if (IsReviewedAssembly(candidate: caller.Assembly, reviewedAssembly: reviewedAssembly)
            && caller == typeof(Configurator.Core.Composition.CompositionCompiler).Assembly.GetType(
                "Configurator.Core.Composition.CompositionYamlParser")
            && called.DeclaringType == typeof(StringReader))
            return true;
        return caller.FullName == "Configurator.Core.Secrets.SecretGenerator"
            && (called.DeclaringType == typeof(System.Security.Cryptography.RandomNumberGenerator)
                || called.DeclaringType?.IsSubclassOf(
                    typeof(System.Security.Cryptography.RandomNumberGenerator)) == true);
    }

    private static bool IsReviewedAssembly(Assembly candidate, Assembly reviewedAssembly) =>
        string.Equals(
            a: candidate.GetName().Name, b: reviewedAssembly.GetName().Name, StringComparison.Ordinal);
}
