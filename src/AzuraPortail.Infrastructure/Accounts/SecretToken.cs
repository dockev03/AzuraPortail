using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Jetons aléatoires de 256 bits. La base ne garde que leur empreinte.</summary>
public static class SecretToken
{
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
