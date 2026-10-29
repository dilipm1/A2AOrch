using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace A2AOrch.Card;

/// <summary>Result of <see cref="JwsDetached.Protect"/>: JWS compact parts with an empty payload segment.</summary>
public record JwsDetachedSignature(string ProtectedHeader, string Signature);

/// <summary>
/// Minimal detached-JWS (RFC 7515 §5.1) for Agent Card signatures (spec §8.4): the JWS
/// *payload* is the canonicalized card, which is transmitted in full elsewhere — so the
/// token itself carries only <c>header_base64url</c> and <c>sig_base64url</c>, while the
/// signing input is <c>header_base64url + "." + base64url(payload)</c>.
/// Supported algorithms follow the key (<see cref="JwsKey"/>): ES256, RS256, HS256.
/// </summary>
public static class JwsDetached
{
    public static JwsDetachedSignature Protect(byte[] payload, JwsKey key)
    {
        var protectedHeader = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(
            new { alg = key.Alg, kid = key.Kid }));

        var signingInput = SigningInput(protectedHeader, payload);
        var signature = key switch
        {
            EcdsaJwsKey ec => ec.Key.SignData(signingInput, HashAlgorithmName.SHA256), // r||s per RFC 7518
            RsaJwsKey rsa => rsa.Key.SignData(signingInput, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            HmacJwsKey mac => HmacSha256(mac.Key, signingInput),
            _ => throw new NotSupportedException($"Unsupported JWS key type: {key.GetType().Name}"),
        };

        return new JwsDetachedSignature(protectedHeader, Base64UrlEncode(signature));
    }

    public static bool Validate(byte[] payload, string protectedHeaderBase64Url, string signatureBase64Url, JwsKey key)
    {
        try
        {
            using var header =
                JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(protectedHeaderBase64Url)));

            if (!header.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != key.Alg)
            {
                return false; // header alg must match the verification key's algorithm
            }

            if (header.RootElement.TryGetProperty("kid", out var kid) &&
                kid.GetString() is { } kidValue && kidValue != key.Kid)
            {
                return false;
            }

            var signature = Base64UrlDecode(signatureBase64Url);
            var signingInput = SigningInput(protectedHeaderBase64Url, payload);
            return key switch
            {
                EcdsaJwsKey ec => ec.Key.VerifyData(signingInput, signature, HashAlgorithmName.SHA256),
                RsaJwsKey rsa => rsa.Key.VerifyData(signingInput, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                HmacJwsKey mac => CryptographicOperations.FixedTimeEquals(HmacSha256(mac.Key, signingInput), signature),
                _ => false,
            };
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException)
        {
            return false; // fail closed on malformed input
        }
    }

    /// <summary>Reads alg/kid from a protected header without trusting it. Null on malformed input.</summary>
    public static (string? Alg, string? Kid)? ReadHeader(string protectedHeaderBase64Url)
    {
        try
        {
            using var document = JsonDocument.Parse(
                Encoding.UTF8.GetString(Base64UrlDecode(protectedHeaderBase64Url)));

            var alg = document.RootElement.TryGetProperty("alg", out var algValue) ? algValue.GetString() : null;
            var kid = document.RootElement.TryGetProperty("kid", out var kidValue) ? kidValue.GetString() : null;
            return (alg, kid);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private static byte[] SigningInput(string protectedHeader, byte[] payload) =>
        Encoding.ASCII.GetBytes(protectedHeader + "." + Base64UrlEncode(payload));

    private static byte[] HmacSha256(byte[] key, byte[] data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(data);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        System.Buffers.Text.Base64Url.EncodeToString(bytes);

    private static byte[] Base64UrlDecode(string value) =>
        System.Buffers.Text.Base64Url.DecodeFromChars(value);
}
