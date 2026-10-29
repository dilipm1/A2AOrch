using System.Security.Cryptography;
using A2AOrch.Card;
using Xunit;

namespace A2AOrch.Tests;

/// <summary>Test keys for signing/verification (ephemeral, generated per test run).</summary>
internal static class TestKeys
{
    internal static EcdsaJwsKey Ec() => new("test-ec-1", ECDsa.Create(ECCurve.NamedCurves.nistP256));
    internal static RsaJwsKey Rs() => new("test-rs-1", RSA.Create(2048));
    internal static HmacJwsKey Hmac() => new("test-hs-1", new byte[32]);
}

/// <summary>
/// Detached-JWS signing/verification of Agent Cards (architecture §4.4, §7.1).
/// Trust code must be proven for the happy path AND the tamper/fail-closed paths.
/// </summary>
public class SignVerifyTests
{
    [Fact]
    public void Signs_And_Verifies_Es256()
    {
        var key = TestKeys.Ec();
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, key);

        Assert.NotNull(card.Signature?.Protected);
        Assert.NotNull(card.Signature?.SignatureValue);
        Assert.True(AgentCardVerifier.Verify(card, key));
    }

    [Fact]
    public void Signs_And_Verifies_Rs256()
    {
        var key = TestKeys.Rs();
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, key);

        Assert.True(AgentCardVerifier.Verify(card, key));
    }

    [Fact]
    public void Signs_And_Verifies_Hs256()
    {
        var key = TestKeys.Hmac();
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, key);

        Assert.True(AgentCardVerifier.Verify(card, key));
    }

    [Fact]
    public void Tampered_Card_Fails_Verification_Es256()
    {
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec());
        var tampered = Samples.TamperedCard();
        tampered.Signature = card.Signature;

        Assert.False(AgentCardVerifier.Verify(tampered, TestKeys.Ec()));
    }

    [Fact]
    public void Wrong_Key_Fails_Verification_Es256()
    {
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec());

        Assert.False(AgentCardVerifier.Verify(card, TestKeys.Ec())); // re-created key => different private key
    }

    [Fact]
    public void Algorithm_Confusion_Fails_Closed()
    {
        // ES256-signed card checked with an HMAC key: alg mismatch must abort, not verify.
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec());

        Assert.False(AgentCardVerifier.Verify(card, TestKeys.Hmac()));
        Assert.False(AgentCardVerifier.Verify(card, TestKeys.Rs()));
    }

    [Fact]
    public void Unsigned_Card_Fails_Closed()
    {
        Assert.False(AgentCardVerifier.Verify(Samples.SampleCard(), TestKeys.Ec()));
    }

    [Fact]
    public void Corrupted_Signature_Bytes_Fail_Closed()
    {
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec());
        card.Signature!.SignatureValue = "not-valid-base64url!!";

        Assert.False(AgentCardVerifier.Verify(card, TestKeys.Ec()));
    }

    [Fact]
    public void Corrupted_Protected_Header_Fails_Closed()
    {
        var card = Samples.SampleCard();
        AgentCardSigner.Sign(card, TestKeys.Ec());
        card.Signature!.Protected = "%%%not-base64url%%%";

        Assert.False(AgentCardVerifier.Verify(card, TestKeys.Ec()));
    }
}
