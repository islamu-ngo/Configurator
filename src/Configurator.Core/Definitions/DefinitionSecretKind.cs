namespace Configurator.Core.Definitions;

public enum DefinitionSecretKind
{
    Uninitialized = 0,
    Password = 1,
    OpaqueToken,
    SymmetricKey,
    PrivateKey,
    PasswordHash,
    Digest,
    ConnectionString,
}
