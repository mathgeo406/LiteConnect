using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LiteConnect.Core.Services;

public sealed record GeneratedSshKeyPair(
    string Algorithm,
    string PrivateKeyPem,
    string PublicKeyOpenSsh,
    string Sha256Fingerprint);

/// <summary>
/// Generates RSA and ECDSA SSH key pairs in PEM / OpenSSH formats and computes
/// SHA-256 public key fingerprints using native .NET cryptography (Phase 4).
/// </summary>
public static class SshKeyService
{
    public static GeneratedSshKeyPair GenerateKeyPair(
        string algorithm = "RSA",
        int keySizeBits = 4096,
        string? passphrase = null,
        string? comment = null)
    {
        string tag = string.IsNullOrWhiteSpace(comment)
            ? $"liteconnect@{Environment.MachineName}"
            : comment.Trim();

        if (algorithm.Equals("ECDSA", StringComparison.OrdinalIgnoreCase))
        {
            var curve = keySizeBits switch
            {
                384 => ECCurve.NamedCurves.nistP384,
                521 => ECCurve.NamedCurves.nistP521,
                _   => ECCurve.NamedCurves.nistP256
            };

            using var ecdsa = ECDsa.Create(curve);
            string privPem = ExportPrivateKeyPem(ecdsa, passphrase);
            byte[] pubBlob = EncodeEcdsaOpenSshBlob(ecdsa, out string keyType);
            string pubLine = $"{keyType} {Convert.ToBase64String(pubBlob)} {tag}";
            string fp = ComputeSha256Fingerprint(pubBlob);

            return new GeneratedSshKeyPair($"ECDSA-{keySizeBits}", privPem, pubLine, fp);
        }
        else
        {
            int bits = keySizeBits is 2048 or 3072 or 4096 ? keySizeBits : 4096;
            using var rsa = RSA.Create(bits);
            string privPem = ExportPrivateKeyPem(rsa, passphrase);
            byte[] pubBlob = EncodeRsaOpenSshBlob(rsa);
            string pubLine = $"ssh-rsa {Convert.ToBase64String(pubBlob)} {tag}";
            string fp = ComputeSha256Fingerprint(pubBlob);

            return new GeneratedSshKeyPair($"RSA-{bits}", privPem, pubLine, fp);
        }
    }

    public static string ComputeSha256Fingerprint(string openSshPublicKeyLine)
    {
        var parts = openSshPublicKeyLine.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new FormatException("Invalid OpenSSH public key format.");

        byte[] blob = Convert.FromBase64String(parts[1]);
        return ComputeSha256Fingerprint(blob);
    }

    private static string ComputeSha256Fingerprint(byte[] keyBlob)
    {
        byte[] hash = SHA256.HashData(keyBlob);
        return $"SHA256:{Convert.ToBase64String(hash).TrimEnd('=')}";
    }

    private static string ExportPrivateKeyPem(AsymmetricAlgorithm alg, string? passphrase)
    {
        if (!string.IsNullOrEmpty(passphrase))
        {
            var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100_000);
            return alg.ExportEncryptedPkcs8PrivateKeyPem(passphrase, pbe);
        }

        return alg.ExportPkcs8PrivateKeyPem();
    }

    private static byte[] EncodeRsaOpenSshBlob(RSA rsa)
    {
        var p = rsa.ExportParameters(false);
        using var ms = new MemoryStream();
        WriteSshString(ms, Encoding.ASCII.GetBytes("ssh-rsa"));
        WriteSshMpInt(ms, p.Exponent!);
        WriteSshMpInt(ms, p.Modulus!);
        return ms.ToArray();
    }

    private static byte[] EncodeEcdsaOpenSshBlob(ECDsa ecdsa, out string keyType)
    {
        var p = ecdsa.ExportParameters(false);
        int coordLen = p.Q.X!.Length;
        string curveName = coordLen switch
        {
            32 => "nistp256",
            48 => "nistp384",
            _  => "nistp521"
        };
        keyType = $"ecdsa-sha2-{curveName}";

        byte[] point = new byte[1 + p.Q.X.Length + p.Q.Y!.Length];
        point[0] = 0x04; // uncompressed point
        p.Q.X.CopyTo(point, 1);
        p.Q.Y.CopyTo(point, 1 + p.Q.X.Length);

        using var ms = new MemoryStream();
        WriteSshString(ms, Encoding.ASCII.GetBytes(keyType));
        WriteSshString(ms, Encoding.ASCII.GetBytes(curveName));
        WriteSshString(ms, point);
        return ms.ToArray();
    }

    private static void WriteSshString(Stream s, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        s.Write(data);
    }

    private static void WriteSshMpInt(Stream s, byte[] unsignedBigEndian)
    {
        bool needsLeadingZero = unsignedBigEndian.Length > 0 && (unsignedBigEndian[0] & 0x80) != 0;
        int totalLen = unsignedBigEndian.Length + (needsLeadingZero ? 1 : 0);
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)totalLen);
        s.Write(len);
        if (needsLeadingZero)
            s.WriteByte(0x00);
        s.Write(unsignedBigEndian);
    }
}
