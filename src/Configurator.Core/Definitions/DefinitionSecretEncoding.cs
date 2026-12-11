namespace Configurator.Core.Definitions;

public enum DefinitionSecretEncoding
{
    Uninitialized = 0,
    Utf8 = 1,
    Base64,
    Base64Url,
    Hex,
    Pkcs8Pem,
    Jwk,
    Jwks,
}
