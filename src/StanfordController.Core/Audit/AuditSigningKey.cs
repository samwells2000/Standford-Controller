using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace StanfordController.Core.Audit;

/// <summary>
/// The key Tempo signs audit trail records with: an ECDSA P-256 key pair created for each user of each computer. The
/// private key never leaves the key file, which is encrypted with the user's Windows login (DPAPI) on Windows and readable
/// only by its owner elsewhere. The public key is written into the audit trail itself, so any computer can check the
/// records without being able to sign new ones.
/// </summary>
/// <remarks>
/// Signatures make a change made outside Tempo (in a spreadsheet, a text editor or a script that recomputes hashes)
/// show up in the integrity check. They cannot stop someone with full control of the computer and the skill to
/// extract the key, so keep the audit folder on a share that is backed up, and compare key fingerprints when
/// reviewing.
/// </remarks>
public sealed class AuditSigningKey : IDisposable
{
    /// <summary>The default name of the key file, kept in the program's data folder (never in the audit folder).</summary>
    public const string DefaultFileName = "audit-signing.key";

    private const byte ProtectedMarker = (byte)'P';
    private const byte PlainMarker = (byte)'R';
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Tempo audit trail signing key");

    private readonly ECDsa _key;

    private AuditSigningKey(ECDsa key)
    {
        _key = key;
        PublicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        Fingerprint = FingerprintOf(PublicKey);
    }

    /// <summary>The public key, base 64 (SubjectPublicKeyInfo), as written into the audit trail.</summary>
    public string PublicKey { get; }

    /// <summary>A short form of <see cref="PublicKey"/> for people to compare, e.g. "3F9A 0C21 77B4 E5D8".</summary>
    public string Fingerprint { get; }

    /// <summary>A new key held only in memory.</summary>
    public static AuditSigningKey Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>
    /// Reads the key file, or creates it with a new key if it is missing or cannot be read (for example a portable copy
    /// moved to another computer, where the old key cannot be decrypted). Records signed with an earlier key still
    /// verify: each file carries the public keys it was signed with.
    /// </summary>
    public static AuditSigningKey LoadOrCreate(string path)
    {
        if (TryLoad(path) is { } existing)
        {
            return existing;
        }

        var created = Create();
        created.Save(path);
        return created;
    }

    private static AuditSigningKey? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var stored = File.ReadAllBytes(path);
            if (stored.Length < 2)
            {
                return null;
            }

            var body = stored[1..];
            byte[] pkcs8;
            if (stored[0] == ProtectedMarker)
            {
                if (!OperatingSystem.IsWindows())
                {
                    return null;
                }

                pkcs8 = Unprotect(body);
            }
            else if (stored[0] == PlainMarker)
            {
                pkcs8 = body;
            }
            else
            {
                return null;
            }

            var key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(pkcs8, out _);
            CryptographicOperations.ZeroMemory(pkcs8);
            return new AuditSigningKey(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Writes the private key, encrypted for the current user on Windows and readable only by its owner elsewhere.</summary>
    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var pkcs8 = _key.ExportPkcs8PrivateKey();
        try
        {
            byte[] stored = OperatingSystem.IsWindows() ? [ProtectedMarker, .. Protect(pkcs8)] : [PlainMarker, .. pkcs8];

            var temp = path + ".tmp";
            File.WriteAllBytes(temp, stored);
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    // A file system without Unix permissions (a FAT USB stick): nothing more can be done.
                }
            }

            File.Move(temp, path, overwrite: true);
            CryptographicOperations.ZeroMemory(stored);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    /// <summary>The signature of <paramref name="data"/>, as 128 lower-case hexadecimal digits.</summary>
    public string Sign(string data) =>
        Convert.ToHexStringLower(_key.SignData(Encoding.UTF8.GetBytes(data), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <summary>True if <paramref name="signature"/> is the signature of <paramref name="data"/> by <paramref name="publicKey"/>.</summary>
    public static bool Verify(string publicKey, string data, string signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(Encoding.UTF8.GetBytes(data), Convert.FromHexString(signature), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>"3F9A 0C21 77B4 E5D8": the first 64 bits of the SHA-256 of the public key.</summary>
    public static string FingerprintOf(string publicKey)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(publicKey)))[..16];
        return string.Join(" ", Enumerable.Range(0, 4).Select(i => hex.Substring(i * 4, 4)));
    }

    public void Dispose() => _key.Dispose();

    [SupportedOSPlatform("windows")]
    private static byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
