using System.Security.Cryptography;

namespace ScrollKeeper.Services.Updates;

/// <summary>
/// Verifies the detached signatures (<c>&lt;asset&gt;.sig</c>) that <c>.github/workflows/release-installer.yml</c>
/// creates for every release file with the <c>UPDATE_SIGNING_KEY</c> secret
/// (<c>openssl dgst -sha256 -sign</c>, see <c>installer/update-signing.sh</c>).
/// The matching <c>UPDATE_PUBLIC_KEY</c> is embedded into the application at publish time.
/// </summary>
/// <remarks>
/// Supported keys: ECDSA (P-256, P-384, P-521) and RSA (2048 bits or more), as a PEM <c>PUBLIC KEY</c>
/// or as the base64 of its DER form. Signatures are made over the SHA-256 digest of the file and may be binary
/// (DER or IEEE P1363 for ECDSA, PKCS#1 v1.5 for RSA) or base64 text.
/// Verification works on the digest, so the caller hashes the file once (while it downloads).
/// </remarks>
public sealed class UpdateSignatureVerifier : IDisposable
{
    /// <summary>Logical name of the embedded public key (see <c>UpdatePublicKeyFile</c> in the project file).</summary>
    public const string ResourceName = "ScrollKeeper.UpdatePublicKey.pem";

    /// <summary>Signatures are tiny (≈72 bytes for P-256, 512 for RSA-4096); anything larger is rejected unread.</summary>
    public const int MaxSignatureBytes = 4096;

    private const int MinRsaKeySize = 2048;
    private const int Sha256Length = 32;

    private readonly ECDsa? _ecdsa;
    private readonly RSA? _rsa;

    private UpdateSignatureVerifier(ECDsa? ecdsa, RSA? rsa)
    {
        _ecdsa = ecdsa;
        _rsa = rsa;
    }

    /// <summary>Loads the public key embedded at publish time, or returns <c>null</c> for builds without one.</summary>
    public static UpdateSignatureVerifier? TryLoadEmbedded()
    {
        using var stream = typeof(UpdateSignatureVerifier).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
            return null;

        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        return string.IsNullOrWhiteSpace(text) ? null : FromPem(text);
    }

    /// <summary>Creates a verifier from a PEM <c>PUBLIC KEY</c> or the base64 of its DER (SubjectPublicKeyInfo).</summary>
    /// <exception cref="CryptographicException">The text is not a supported public key.</exception>
    public static UpdateSignatureVerifier FromPem(string publicKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKey);

        var spki = DecodePublicKey(publicKey);

        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            return new UpdateSignatureVerifier(ecdsa, null);
        }
        catch (CryptographicException)
        {
            ecdsa.Dispose();
        }

        var rsa = RSA.Create();
        try
        {
            rsa.ImportSubjectPublicKeyInfo(spki, out _);
        }
        catch (CryptographicException ex)
        {
            rsa.Dispose();
            throw new CryptographicException("The update public key must be an ECDSA or RSA public key.", ex);
        }

        if (rsa.KeySize < MinRsaKeySize)
        {
            rsa.Dispose();
            throw new CryptographicException($"The update RSA public key must have at least {MinRsaKeySize} bits.");
        }

        return new UpdateSignatureVerifier(null, rsa);
    }

    /// <summary>
    /// Checks <paramref name="signature"/> (the contents of the <c>.sig</c> file) against the SHA-256
    /// digest of the downloaded file. Never throws for a malformed signature; it simply does not verify.
    /// </summary>
    public bool VerifySha256(ReadOnlySpan<byte> sha256, ReadOnlySpan<byte> signature)
    {
        if (sha256.Length != Sha256Length || signature.IsEmpty || signature.Length > MaxSignatureBytes)
            return false;

        // Binary first (what openssl writes); then base64 text, for signatures pasted or stored as text.
        if (VerifyCore(sha256, signature))
            return true;

        return TryDecodeBase64(signature, out var decoded) && VerifyCore(sha256, decoded);
    }

    public void Dispose()
    {
        _ecdsa?.Dispose();
        _rsa?.Dispose();
    }

    private bool VerifyCore(ReadOnlySpan<byte> sha256, ReadOnlySpan<byte> signature)
    {
        try
        {
            if (_ecdsa is not null)
            {
                return _ecdsa.VerifyHash(sha256, signature, DSASignatureFormat.Rfc3279DerSequence)
                       || (signature.Length == _ecdsa.GetMaxSignatureSize(DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                           && _ecdsa.VerifyHash(sha256, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            }

            return _rsa!.VerifyHash(sha256, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static byte[] DecodePublicKey(string text)
    {
        if (text.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            if (!PemEncoding.TryFind(text, out var fields))
                throw new CryptographicException("The update public key is not valid PEM.");

            var label = text.AsSpan()[fields.Label];
            if (!label.SequenceEqual("PUBLIC KEY"))
                throw new CryptographicException(
                    $"The update public key must be a PEM \"PUBLIC KEY\", not \"{label}\".");

            return Convert.FromBase64String(text[fields.Base64Data]);
        }

        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The update public key is neither PEM nor base64.", ex);
        }
    }

    private static bool TryDecodeBase64(ReadOnlySpan<byte> utf8, out byte[] decoded)
    {
        decoded = [];

        // Base64 text only: letters, digits, + / = and whitespace.
        foreach (var b in utf8)
        {
            if (!(b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9'
                    or (byte)'+' or (byte)'/' or (byte)'=' or (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t'))
                return false;
        }

        Span<char> chars = stackalloc char[utf8.Length];
        for (var i = 0; i < utf8.Length; i++)
            chars[i] = (char)utf8[i];

        var buffer = new byte[utf8.Length];
        if (!Convert.TryFromBase64Chars(chars, buffer, out var written) || written == 0)
            return false;

        decoded = buffer[..written];
        return true;
    }
}
