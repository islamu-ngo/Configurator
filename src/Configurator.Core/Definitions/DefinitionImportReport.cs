namespace Configurator.Core.Definitions;

using System.Text.Json;
using Configurator.Core.Composition;

/// <summary>Immutable value-free facts with no reference or lazy access to private evidence.</summary>
public sealed record DefinitionImportReport : DefinitionImportFacts
{
    internal DefinitionImportReport(Definition packed, DefinitionImportFacts facts) : base(facts) =>
        DefinitionDigest = packed.Digest.ToString();

    public string DefinitionDigest { get; }
}
