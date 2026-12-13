namespace Configurator.Core.Definitions;

public enum DefinitionRestartRequirement
{
    Uninitialized = 0,
    Unspecified = 1,
    None,
    Process,
    Deployment
}
