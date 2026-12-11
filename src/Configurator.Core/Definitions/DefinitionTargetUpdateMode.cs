namespace Configurator.Core.Definitions;

public enum DefinitionTargetUpdateMode
{
    Uninitialized = 0,
    Unspecified = 1,
    Create,
    Merge,
    Replace,
    Import,
    Reconcile,
    GenerationOnly
}
