namespace Configurator.Core.Definitions;

public enum DefinitionSecretAlgorithm
{
    Uninitialized = 0,
    Hs256 = 1,
    Hs384,
    Hs512,
    Aes128,
    Aes192,
    Aes256,
    Rs256,
    Ps256,
    Es256,
    Es384,
    Es512,
    Argon2id,
    Pbkdf2Sha256,
    Pbkdf2Sha512,
    AspNetIdentityV3,
    Bcrypt,
    Sha256,
    Sha384,
    Sha512,
}
