using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Security;

/// <summary>
/// Chiffre (AES-256-GCM) ce qui doit rester lisible plus tard sans l'être dans la base ou ses
/// sauvegardes. Le « contexte » lie le résultat à son usage : il ne se déchiffre pas ailleurs.
/// </summary>
public sealed class SecretProtector
{
    private const int KeyLength = 32;
    private const byte Version = 1;

    /// <summary>Clé des fichiers <c>appsettings.Development.json</c>, publique puisqu'elle est dans le dépôt.</summary>
    private static ReadOnlySpan<byte> DevelopmentKey => "cle-de-developpement-32-octets!!"u8;

    private readonly byte[] _key;

    public bool UsesDevelopmentKey => _key.AsSpan().SequenceEqual(DevelopmentKey);

    /// <summary>Refus de démarrer avec la clé de développement ailleurs qu'en développement.</summary>
    public void RequireOwnKey(bool isDevelopment)
    {
        if (!isDevelopment && UsesDevelopmentKey)
        {
            throw new InvalidOperationException("Réglage 'Portal:SecretKey' : la clé de développement est refusée ici.");
        }
    }

    public SecretProtector(IOptions<PortalOptions> options)
    {
        var buffer = new byte[KeyLength];
        if (!Convert.TryFromBase64String(options.Value.SecretKey ?? string.Empty, buffer, out var written)
            || written != KeyLength)
        {
            throw new InvalidOperationException("Réglage 'Portal:SecretKey' absent ou invalide : 32 octets en base64.");
        }

        _key = buffer;
    }

    private static int NonceLength => AesGcm.NonceByteSizes.MaxSize;

    private static int TagLength => AesGcm.TagByteSizes.MaxSize;

    public byte[] Protect(ReadOnlySpan<byte> plain, string context)
    {
        var result = new byte[1 + NonceLength + TagLength + plain.Length];
        result[0] = Version;
        var nonce = result.AsSpan(1, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagLength);
        aes.Encrypt(
            nonce,
            plain,
            result.AsSpan(1 + NonceLength + TagLength),
            result.AsSpan(1 + NonceLength, TagLength),
            Encoding.UTF8.GetBytes(context));
        return result;
    }

    /// <exception cref="CryptographicException">Contenu altéré, autre clé ou autre contexte.</exception>
    public byte[] Unprotect(ReadOnlySpan<byte> data, string context)
    {
        if (data.Length < 1 + NonceLength + TagLength || data[0] != Version)
        {
            throw new CryptographicException("Format de secret inconnu.");
        }

        var plain = new byte[data.Length - 1 - NonceLength - TagLength];
        using var aes = new AesGcm(_key, TagLength);
        aes.Decrypt(
            data.Slice(1, NonceLength),
            data[(1 + NonceLength + TagLength)..],
            data.Slice(1 + NonceLength, TagLength),
            plain,
            Encoding.UTF8.GetBytes(context));
        return plain;
    }
}
