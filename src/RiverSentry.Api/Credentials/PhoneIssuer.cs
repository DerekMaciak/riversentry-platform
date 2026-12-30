using System.Security.Cryptography;

namespace RiverSentry.Api.Credentials;

/// <summary>
/// The key that signs phone certificates and the revocation list, from app settings. Without it nothing can be
/// enrolled, approved or issued, and the screens say so. The key is never logged or returned.
/// </summary>
public sealed class PhoneIssuer : IDisposable
{
    public const string KeySetting = "PhoneCredentials:IssuerKey";
    public const string NotConfigured = "Phone certificates are not configured on this server.";

    private readonly ECDsa? _key;

    public PhoneIssuer(IConfiguration configuration, ILogger<PhoneIssuer> logger)
    {
        var text = configuration[KeySetting]?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            _key = Load(text);
            var p = _key.ExportParameters(false);
            PublicKey = [.. p.Q.X!, .. p.Q.Y!];
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            _key = null;
            // Never the exception: it can quote the value.
            logger.LogError("The phone certificate issuer key cannot be read. Phone certificates are unavailable.");
        }
    }

    /// <summary>A PEM block, or the PKCS#8 key as one line of base64.</summary>
    private static ECDsa Load(string text)
    {
        var key = ECDsa.Create();
        try
        {
            if (text.StartsWith("-----", StringComparison.Ordinal)) key.ImportFromPem(text.Replace("\\n", "\n"));
            else key.ImportPkcs8PrivateKey(Convert.FromBase64String(text), out _);
            // By curve, not size: other 256-bit curves would make signatures no tower accepts.
            if (key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                throw new CryptographicException("Not a P-256 key.");
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public bool Configured => _key is not null;

    /// <summary>X then Y, 64 bytes; null when not configured.</summary>
    public byte[]? PublicKey { get; }

    public byte[] Sign(byte[] message)
    {
        lock (_key!)
            return _key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public void Dispose() => _key?.Dispose();
}
