using System.Security.Cryptography;
using RiverSentry.Api.Security;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.Identity;
using RiverSentry.Contracts.Remote;

namespace RiverSentry.Api.Remote;

/// <summary>
/// The online command key and its certificate, from app settings. The root keys and the permanent key are never
/// given to the server. Without a working key and certificate nothing can be signed, and the screens say so.
/// </summary>
public sealed class RemoteSigner : IDisposable
{
    public const string KeySetting = "RemoteCommands:CommandKey";
    public const string CertificateSetting = "RemoteCommands:CommandCertificate";

    private readonly ECDsa? _key;

    public RemoteSigner(IConfiguration configuration, ILogger<RemoteSigner> logger)
    {
        var key = configuration[KeySetting];
        var certificate = configuration[CertificateSetting];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(certificate))
        {
            Unavailable = "No command key is configured on this server.";
            return;
        }

        try
        {
            var parsed = RemoteWire.ParseCertificate(Convert.FromHexString(certificate.Trim()));
            var loaded = Load(key.Trim());
            var p = loaded.ExportParameters(false);
            if (parsed is not { Role: RemoteWire.CommandRole }
                || !parsed.PublicKey.AsSpan().SequenceEqual([.. p.Q.X!, .. p.Q.Y!]))
            {
                loaded.Dispose();
                Unavailable = "The configured certificate is not for the configured command key.";
            }
            else
            {
                (_key, Certificate) = (loaded, parsed);
            }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            Unavailable = "The configured command key or certificate cannot be read.";
        }

        // Never the exception: it can quote the value.
        if (Unavailable is not null) logger.LogError("Remote commands are unavailable. {Why}", Unavailable);
    }

    /// <summary>A PEM block, or the PKCS#8 key as one line of base64.</summary>
    private static ECDsa Load(string text)
    {
        var key = ECDsa.Create();
        try
        {
            if (text.StartsWith("-----", StringComparison.Ordinal)) key.ImportFromPem(text.Replace("\\n", "\n"));
            else key.ImportPkcs8PrivateKey(Convert.FromBase64String(text), out _);
            if (key.KeySize != 256) throw new CryptographicException("Not a P-256 key.");
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public string? Unavailable { get; }
    public RemoteCertificate? Certificate { get; }

    public byte[] Sign(byte[] message)
    {
        lock (_key!)
            return _key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public void Dispose() => _key?.Dispose();
}

/// <summary>
/// Who may command towers: one River Sentry administrator, named in configuration by account id or sign-in
/// email. Being an administrator is not enough, and no screen or API can grant it.
/// </summary>
public sealed class RemoteOwner(IConfiguration configuration)
{
    public const string Setting = "RemoteCommands:Owner";

    public bool Is(EffectiveAccess access, string? email)
    {
        var owner = configuration[Setting]?.Trim();
        if (string.IsNullOrEmpty(owner) || !access.IsPlatformAdmin) return false;
        return Guid.TryParse(owner, out var id)
            ? id == access.UserId
            : string.Equals(owner, email?.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The second sign-in step for remote commands. A setting of its own, so that relaxing it for tower keys on a
/// test system does not relax it here.
/// </summary>
public sealed class RemoteMfaPolicy(bool required)
{
    public const string Setting = "Authentication:RequireMfaForRemoteCommands";
    public const string Refusal =
        "This needs a second sign-in step, and your sign-in does not show one. Sign out, sign in again with your "
        + "second step, and retry.";

    public bool Satisfies(System.Security.Claims.ClaimsPrincipal user) => new MfaPolicy(required).Satisfies(user);

    public static RemoteMfaPolicy From(IConfiguration configuration, IHostEnvironment environment) => new(
        configuration.GetValue<bool?>(Setting)
        ?? !(environment.IsDevelopment() || environment.IsEnvironment("Testing")));
}
