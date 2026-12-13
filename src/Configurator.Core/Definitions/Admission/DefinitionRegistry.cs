namespace Configurator.Core.Definitions;

public sealed class DefinitionRegistry
{
    private readonly Definition[] _definitions;

    public DefinitionRegistry(IEnumerable<Definition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        _definitions = definitions.Take(4097).ToArray();
        if (_definitions.Length > 4096 || _definitions.Any(item => item is null))
            throw new DefinitionException(DefinitionDiagnosticCodes.RegistryLimit);
        foreach (var group in _definitions.GroupBy(item => (item.FamilyId, item.Revision)))
            if (group.Select(item => item.Digest).Distinct().Count() > 1)
                throw new DefinitionException(DefinitionDiagnosticCodes.RevisionConflict);
        _definitions = _definitions.DistinctBy(item => item.Digest).ToArray();
    }

    public IReadOnlyList<Definition> Definitions => Array.AsReadOnly(_definitions);

    public Definition Resolve(Guid familyId, string? appVersion = null, ArtifactDigest? digest = null)
    {
        Definition[] family = _definitions.Where(item => item.FamilyId == familyId).ToArray();
        if (family.Length == 0) throw new DefinitionException(DefinitionDiagnosticCodes.FamilyUnknown);
        Definition[] compatible = family.Where(item =>
            appVersion is null || item.ApplicationVersions.Contains(appVersion, StringComparer.Ordinal)).ToArray();
        if (compatible.Length == 0) throw new DefinitionException(DefinitionDiagnosticCodes.VersionIncompatible);
        if (appVersion is null && digest is null && compatible.Length != 1)
            throw new DefinitionException(DefinitionDiagnosticCodes.SelectionAmbiguous);
        Definition? selected = compatible.Where(item => digest is null || item.Digest == digest)
            .OrderByDescending(item => item.Revision).FirstOrDefault();
        return selected ?? throw new DefinitionException(DefinitionDiagnosticCodes.DigestMismatch);
    }
}
