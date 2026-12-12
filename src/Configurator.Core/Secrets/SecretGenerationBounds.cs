namespace Configurator.Core.Secrets;

using Configurator.Core.Definitions;

/// <summary>
/// Schema-derived bounds and 128-bit entropy floor for local secret generation options.
/// Clients use this contract to constrain UI controls without duplicating cryptographic policy math.
/// </summary>
public sealed record SecretGenerationBounds
{
    public const int AbsoluteMinPasswordLength = 1;
    public const int AbsoluteMaxPasswordLength = 1024;
    public const int AbsoluteMinBytes = 16;
    public const int AbsoluteMaxBytes = 4096;
    public const int MaxAdditionalForbiddenCharacters = 256;
    public const double MinimumEntropyBits = 128.0;

    private SecretGenerationBounds() { }

    public DefinitionSecretKind Kind { get; init; }
    public bool SupportsOptions { get; init; }
    public bool IsPasswordBased { get; init; }
    public bool IsByteTokenBased { get; init; }
    public int MinLength { get; init; }
    public int MaxLength { get; init; }
    public int DefaultLength { get; init; }
    public int MinBytes { get; init; }
    public int MaxBytes { get; init; }
    public int DefaultBytes { get; init; }
    public bool AllowsLowercaseToggle { get; init; }
    public bool AllowsUppercaseToggle { get; init; }
    public bool AllowsDigitsToggle { get; init; }
    public bool AllowsSymbolsToggle { get; init; }
    public bool RequireLowercase { get; init; }
    public bool RequireUppercase { get; init; }
    public bool RequireDigits { get; init; }
    public bool RequireSymbols { get; init; }
    public string EffectiveAllowedSymbols { get; init; } = "";
    public string ExcludedCharacters { get; init; } = "";
    public int RequiredCharacterCount { get; init; }
    public int EffectiveAlphabetSize { get; init; }
    public int ExactByteCount { get; init; }

    internal DefinitionSecretSpecification? PasswordSpecification { get; init; }
    internal PasswordAlphabet Alphabet { get; init; } = new(Lower: "", Upper: "", Digits: "", Symbols: "");

    public static SecretGenerationBounds From(DefinitionSecretSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (!DefinitionSecretVocabulary.IsAdmitted(specification) ||
            specification.Acquisition != DefinitionSecretAcquisition.Local ||
            specification.Generation is null)
        {
            return new SecretGenerationBounds { Kind = specification.Kind, SupportsOptions = false };
        }

        if (specification.Kind == DefinitionSecretKind.Password)
            return FromPassword(specification.Kind, specification);

        if (specification.Kind is DefinitionSecretKind.Digest or DefinitionSecretKind.PasswordHash &&
            specification.Generation.Input == DefinitionSecretInput.Generated &&
            specification.Generation.Password is { Kind: DefinitionSecretKind.Password } password)
        {
            return FromPassword(specification.Kind, password);
        }

        if (specification.Kind is DefinitionSecretKind.OpaqueToken or DefinitionSecretKind.SymmetricKey)
            return FromBytes(specification, specification.Generation.Bytes);

        return new SecretGenerationBounds { Kind = specification.Kind, SupportsOptions = false };
    }

    internal static (int Floor, int Exact) ByteRequirements(DefinitionSecretAlgorithm? algorithm) => algorithm switch
    {
        DefinitionSecretAlgorithm.Hs256 => (32, 0),
        DefinitionSecretAlgorithm.Hs384 => (48, 0),
        DefinitionSecretAlgorithm.Hs512 => (64, 0),
        DefinitionSecretAlgorithm.Aes128 => (AbsoluteMinBytes, 16),
        DefinitionSecretAlgorithm.Aes192 => (AbsoluteMinBytes, 24),
        DefinitionSecretAlgorithm.Aes256 => (AbsoluteMinBytes, 32),
        _ => (AbsoluteMinBytes, 0)
    };

    private static SecretGenerationBounds FromBytes(DefinitionSecretSpecification specification, int requestedBytes)
    {
        var (floor, exact) = ByteRequirements(specification.Algorithm);
        int minBytes = Math.Clamp(value: Math.Max(val1: floor, val2: specification.Constraints.MinBytes), min: AbsoluteMinBytes, max: AbsoluteMaxBytes);
        int maxBytes = Math.Min(val1: AbsoluteMaxBytes, val2: specification.Constraints.MaxBytes);
        if (exact != 0)
        {
            bool exactValid = exact >= minBytes && exact <= maxBytes;
            return new SecretGenerationBounds
            {
                Kind = specification.Kind,
                SupportsOptions = false,
                IsByteTokenBased = true,
                MinBytes = exact,
                MaxBytes = exact,
                DefaultBytes = exactValid ? exact : 0,
                ExactByteCount = exact
            };
        }

        bool feasible = minBytes <= maxBytes;
        int defaultBytes = feasible
            ? Math.Clamp(value: requestedBytes, min: minBytes, max: maxBytes)
            : minBytes;
        return new SecretGenerationBounds
        {
            Kind = specification.Kind,
            SupportsOptions = feasible,
            IsByteTokenBased = true,
            MinBytes = minBytes,
            MaxBytes = maxBytes,
            DefaultBytes = defaultBytes
        };
    }

    /// <summary>Evaluates candidate options against both schema bounds and the 128-bit entropy floor.</summary>
    public SecretGenerationAssessment Evaluate(SecretGenerationOptions? options)
    {
        if (!SupportsOptions)
        {
            if (ExactByteCount != 0)
                return new()
                {
                    MeetsSchemaBounds = true,
                    MeetsCategoryPolicy = true,
                    MeetsEntropyFloor = true,
                    EntropyBits = ExactByteCount * 8.0,
                    EffectiveAlphabetSize = 256,
                    ErrorCode = null
                };
            return new() { ErrorCode = "secret-generation-unavailable" };
        }

        if (IsByteTokenBased)
            return AssessBytes(options?.Bytes ?? DefaultBytes);
        return AssessPassword(options ?? SecretGenerationOptions.FromBounds(this));
    }

    private SecretGenerationAssessment AssessBytes(int targetBytes)
    {
        bool inBounds = targetBytes >= MinBytes && targetBytes <= MaxBytes;
        double bytesEntropyBits = targetBytes * 8.0;
        bool meetsByteEntropy = targetBytes >= AbsoluteMinBytes && bytesEntropyBits >= MinimumEntropyBits;
        string? byteError = !inBounds ? "secret-options-out-of-bounds"
            : !meetsByteEntropy ? "secret-generation-entropy-insufficient"
            : null;
        return new()
        {
            MeetsSchemaBounds = inBounds,
            MeetsCategoryPolicy = true,
            MeetsEntropyFloor = meetsByteEntropy,
            EntropyBits = bytesEntropyBits,
            EffectiveAlphabetSize = 256,
            ErrorCode = byteError
        };
    }

    private SecretGenerationAssessment AssessPassword(SecretGenerationOptions resolved)
    {
        DefinitionSecretSpecification spec = PasswordSpecification!;
        if (resolved.AdditionalForbiddenCharacters.Length > MaxAdditionalForbiddenCharacters ||
            resolved.AdditionalForbiddenCharacters.Any(c => char.IsControl(c)))
            return new() { ErrorCode = "secret-options-out-of-bounds" };

        PasswordAlphabet selected = Alphabet.Select(resolved);
        if (!selected.Satisfies(this)) return SecretGenerationAssessment.InvalidCategoryPolicy();

        int targetLength = resolved.Length ?? DefaultLength;
        var (minimum, maximum) = SchemaRange(spec, RequiredCharacterCount);
        bool inSchemaBounds = targetLength >= minimum && targetLength <= maximum;
        return AssessEntropy(targetLength: targetLength, alphabetSize: selected.Size, inSchemaBounds);
    }

    private SecretGenerationAssessment AssessEntropy(int targetLength, int alphabetSize, bool inSchemaBounds)
    {
        int freePositions = Math.Max(val1: 0, val2: targetLength - RequiredCharacterCount);
        double entropy = alphabetSize < 2 ? 0.0 : freePositions * Math.Log2(alphabetSize);
        bool meetsEntropy = alphabetSize >= 2 && targetLength >= MinLength && entropy >= MinimumEntropyBits;

        string? code = !inSchemaBounds ? "secret-options-out-of-bounds"
            : !meetsEntropy ? "secret-generation-entropy-insufficient"
            : null;
        return new()
        {
            MeetsSchemaBounds = inSchemaBounds,
            MeetsCategoryPolicy = true,
            MeetsEntropyFloor = meetsEntropy,
            EntropyBits = entropy,
            EffectiveAlphabetSize = alphabetSize,
            ErrorCode = code
        };
    }

    private static (int Minimum, int Maximum) SchemaRange(DefinitionSecretSpecification specification, int requiredCount)
    {
        int maximum = Math.Min(val1: specification.MaxLength ?? AbsoluteMaxPasswordLength,
            val2: Math.Min(val1: AbsoluteMaxPasswordLength, val2: specification.Constraints.MaxUtf8Bytes ?? AbsoluteMaxPasswordLength));
        int minimum = Math.Max(val1: AbsoluteMinPasswordLength, val2: Math.Max(val1: specification.MinLength, val2: requiredCount));
        return (minimum, maximum);
    }

    private static SecretGenerationBounds FromPassword(DefinitionSecretKind kind, DefinitionSecretSpecification specification)
    {
        DefinitionSecretConstraints policy = specification.Constraints;
        if (!SecretValueValidator.IsPasswordPolicyValid(policy))
            return new SecretGenerationBounds { Kind = kind, SupportsOptions = false };

        PasswordAlphabet alphabet = PasswordAlphabet.From(policy);
        int requiredCount = policy.MinLowercase + policy.MinUppercase + policy.MinDigits + policy.MinSymbols;
        var (schemaMinLength, maxLength) = SchemaRange(specification, requiredCount);
        if (!alphabet.Satisfies(policy) || alphabet.Size < 2 || schemaMinLength > maxLength)
            return new SecretGenerationBounds { Kind = kind, SupportsOptions = false };

        int entropyFloorLength = MinimumLength(schemaMinLength: schemaMinLength, maxLength: maxLength,
            requiredCount: requiredCount, alphabetSize: alphabet.Size);
        return PasswordBounds(kind, specification, alphabet, requiredCount: requiredCount,
            entropyFloorLength: entropyFloorLength, maxLength: maxLength);
    }

    private static int MinimumLength(int schemaMinLength, int maxLength, int requiredCount, int alphabetSize)
    {
        double bitsPerDraw = Math.Log2(alphabetSize);
        int length = schemaMinLength;
        while (length <= maxLength && (length - requiredCount) * bitsPerDraw < MinimumEntropyBits)
            length++;
        return length;
    }

    private static SecretGenerationBounds PasswordBounds(DefinitionSecretKind kind, DefinitionSecretSpecification specification,
        PasswordAlphabet alphabet, int requiredCount, int entropyFloorLength, int maxLength)
    {
        var policy = specification.Constraints;
        bool feasible = entropyFloorLength <= maxLength;
        int defaultLength = feasible
            ? Math.Clamp(value: specification.Generation?.Length ?? 32, min: entropyFloorLength, max: maxLength)
            : entropyFloorLength;

        return new SecretGenerationBounds
        {
            Kind = kind,
            SupportsOptions = feasible,
            IsPasswordBased = true,
            MinLength = entropyFloorLength,
            MaxLength = maxLength,
            DefaultLength = defaultLength,
            AllowsLowercaseToggle = policy.MinLowercase == 0 && alphabet.Lower.Length > 0,
            AllowsUppercaseToggle = policy.MinUppercase == 0 && alphabet.Upper.Length > 0,
            AllowsDigitsToggle = policy.MinDigits == 0 && alphabet.Digits.Length > 0,
            AllowsSymbolsToggle = policy.MinSymbols == 0 && alphabet.Symbols.Length > 0,
            RequireLowercase = policy.MinLowercase > 0,
            RequireUppercase = policy.MinUppercase > 0,
            RequireDigits = policy.MinDigits > 0,
            RequireSymbols = policy.MinSymbols > 0,
            EffectiveAllowedSymbols = alphabet.Symbols,
            ExcludedCharacters = policy.ForbiddenCharacters,
            RequiredCharacterCount = requiredCount,
            EffectiveAlphabetSize = alphabet.Size,
            PasswordSpecification = specification,
            Alphabet = alphabet
        };
    }
}

/// <summary>Result of validating <see cref="SecretGenerationOptions"/> against <see cref="SecretGenerationBounds"/>.</summary>
public sealed record SecretGenerationAssessment
{
    public bool IsValid => MeetsSchemaBounds && MeetsCategoryPolicy && MeetsEntropyFloor && ErrorCode is null;
    public bool MeetsSchemaBounds { get; init; }
    public bool MeetsCategoryPolicy { get; init; }
    public bool MeetsEntropyFloor { get; init; }
    public double EntropyBits { get; init; }
    public int EffectiveAlphabetSize { get; init; }
    public required string? ErrorCode { get; init; }

    internal static SecretGenerationAssessment InvalidCategoryPolicy() =>
        new() { MeetsSchemaBounds = true, ErrorCode = "secret-generation-policy-invalid" };
}
