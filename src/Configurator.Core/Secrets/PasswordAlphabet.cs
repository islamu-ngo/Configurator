namespace Configurator.Core.Secrets;

using Configurator.Core.Definitions;

/// <summary>Ordered, disjoint character pools shared by the entropy preview and generator.</summary>
internal readonly record struct PasswordAlphabet(string Lower, string Upper, string Digits, string Symbols)
{
    internal int Size => Lower.Length + Upper.Length + Digits.Length + Symbols.Length;

    internal static PasswordAlphabet From(DefinitionSecretConstraints policy)
    {
        string Allowed(string pool) =>
            new(pool.Where(c => !policy.ForbiddenCharacters.Contains(c, StringComparison.Ordinal)).ToArray());

        // Policy admission already requires distinct printable, non-alphanumeric symbols.
        return new(Lower: Allowed("abcdefghijklmnopqrstuvwxyz"), Upper: Allowed("ABCDEFGHIJKLMNOPQRSTUVWXYZ"),
            Digits: Allowed("0123456789"), Symbols: Allowed(policy.AllowedSymbols));
    }

    internal PasswordAlphabet Select(SecretGenerationOptions? options)
    {
        if (options is null) return this;
        string extra = options.AdditionalForbiddenCharacters;
        string SelectPool(string pool, bool? enabled)
        {
            if (enabled == false) return "";
            if (extra.Length == 0) return pool;
            return new string(pool.Where(c => !extra.Contains(c, StringComparison.Ordinal)).ToArray());
        }

        return new(Lower: SelectPool(Lower, options.IncludeLowercase), Upper: SelectPool(Upper, options.IncludeUppercase),
            Digits: SelectPool(Digits, options.IncludeDigits), Symbols: SelectPool(Symbols, options.IncludeSymbols));
    }

    internal bool Satisfies(DefinitionSecretConstraints policy) =>
        (policy.MinLowercase == 0 || Lower.Length > 0) && (policy.MinUppercase == 0 || Upper.Length > 0)
        && (policy.MinDigits == 0 || Digits.Length > 0) && (policy.MinSymbols == 0 || Symbols.Length > 0);

    internal bool Satisfies(SecretGenerationBounds bounds) =>
        (!bounds.RequireLowercase || Lower.Length > 0) && (!bounds.RequireUppercase || Upper.Length > 0)
        && (!bounds.RequireDigits || Digits.Length > 0) && (!bounds.RequireSymbols || Symbols.Length > 0);
}
