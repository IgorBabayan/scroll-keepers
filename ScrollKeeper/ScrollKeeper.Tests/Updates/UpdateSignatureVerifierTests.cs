using System.Security.Cryptography;
using System.Text;
using ScrollKeeper.Services.Updates;

namespace ScrollKeeper.Tests.Updates;

public sealed class UpdateSignatureVerifierTests
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("ScrollKeeper-Setup-0.2.0.exe contents");
    private static readonly byte[] Digest = SHA256.HashData(Payload);

    [Fact]
    public void VerifySha256_AcceptsEcdsaDerSignature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());

        var signature = key.SignHash(Digest, DSASignatureFormat.Rfc3279DerSequence);

        Assert.True(verifier.VerifySha256(Digest, signature));
    }

    [Fact]
    public void VerifySha256_AcceptsEcdsaP1363Signature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());

        var signature = key.SignHash(Digest, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        Assert.True(verifier.VerifySha256(Digest, signature));
    }

    [Fact]
    public void VerifySha256_AcceptsRsaPkcs1Signature()
    {
        using var key = RSA.Create(2048);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());

        var signature = key.SignHash(Digest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        Assert.True(verifier.VerifySha256(Digest, signature));
    }

    [Fact]
    public void VerifySha256_AcceptsBase64TextSignature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());

        var text = Convert.ToBase64String(key.SignHash(Digest, DSASignatureFormat.Rfc3279DerSequence)) + "\n";

        Assert.True(verifier.VerifySha256(Digest, Encoding.ASCII.GetBytes(text)));
    }

    [Fact]
    public void FromPem_AcceptsBase64PublicKeyWithoutPemHeaders()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));

        Assert.True(verifier.VerifySha256(Digest, key.SignHash(Digest, DSASignatureFormat.Rfc3279DerSequence)));
    }

    [Fact]
    public void VerifySha256_RejectsTamperedFile()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());
        var signature = key.SignHash(Digest, DSASignatureFormat.Rfc3279DerSequence);

        var tampered = SHA256.HashData(Encoding.UTF8.GetBytes("ScrollKeeper-Setup-0.2.0.exe c0ntents"));

        Assert.False(verifier.VerifySha256(tampered, signature));
    }

    [Fact]
    public void VerifySha256_RejectsSignatureOfAnotherKey()
    {
        using var trusted = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(trusted.ExportSubjectPublicKeyInfoPem());

        Assert.False(verifier.VerifySha256(Digest, attacker.SignHash(Digest, DSASignatureFormat.Rfc3279DerSequence)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(UpdateSignatureVerifier.MaxSignatureBytes + 1)]
    public void VerifySha256_RejectsMalformedSignatureWithoutThrowing(int length)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());

        Assert.False(verifier.VerifySha256(Digest, new byte[length]));
    }

    [Fact]
    public void VerifySha256_RejectsDigestOfWrongLength()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem());
        var sha512 = SHA512.HashData(Payload);

        Assert.False(verifier.VerifySha256(sha512, key.SignHash(sha512, DSASignatureFormat.Rfc3279DerSequence)));
    }

    [Fact]
    public void FromPem_RejectsPrivateKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Throws<CryptographicException>(() => UpdateSignatureVerifier.FromPem(key.ExportPkcs8PrivateKeyPem()));
    }

    [Fact]
    public void FromPem_RejectsWeakRsaKey()
    {
        using var key = RSA.Create(1024);

        Assert.Throws<CryptographicException>(() => UpdateSignatureVerifier.FromPem(key.ExportSubjectPublicKeyInfoPem()));
    }

    [Theory]
    [InlineData("not a key")]
    [InlineData("-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")]
    public void FromPem_RejectsInvalidKey(string text) =>
        Assert.Throws<CryptographicException>(() => UpdateSignatureVerifier.FromPem(text));
}
