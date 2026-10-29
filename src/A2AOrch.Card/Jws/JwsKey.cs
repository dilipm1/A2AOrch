using System.Security.Cryptography;

namespace A2AOrch.Card;

/// <summary>
/// A signing/verification key carrying its JWS algorithm identity. The alg is dictated by the key
/// itself (never by the incoming token header), which removes the algorithm-confusion class of bugs.
/// </summary>
public abstract record JwsKey(string Kid, string Alg);

public sealed record EcdsaJwsKey(string Kid, ECDsa Key) : JwsKey(Kid, "ES256")
{
    public void Dispose() => Key.Dispose();
}

public sealed record RsaJwsKey(string Kid, RSA Key) : JwsKey(Kid, "RS256")
{
    public void Dispose() => Key.Dispose();
}

public sealed record HmacJwsKey(string Kid, byte[] Key) : JwsKey(Kid, "HS256");
