using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AzuraPortail.Core.Accounts;

/// <summary>
/// Code à usage unique selon l'heure (RFC 6238) : 6 chiffres, 30 s. SHA-1 est la seule variante que
/// toutes les applications comprennent ; elle reste sûre dans un HMAC.
/// </summary>
public static class Totp
{
    public const int SecretLength = 20;

    public const int Digits = 6;

    public const int StepSeconds = 30;

    /// <summary>Pas acceptés avant et après l'heure du serveur.</summary>
    public const int Tolerance = 1;

    public static long StepAt(DateTimeOffset instant) => instant.ToUnixTimeSeconds() / StepSeconds;

    public static string Code(ReadOnlySpan<byte> secret, long step)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(secret, counter, hash);
        var number = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[^1] & 0x0F)..]) & int.MaxValue;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Pas auquel correspond le code, ou nul. Un pas inférieur ou égal à <paramref name="lastUsedStep"/>
    /// est refusé : un code ne sert qu'une fois.
    /// </summary>
    public static long? Match(ReadOnlySpan<byte> secret, string code, DateTimeOffset now, long lastUsedStep)
    {
        var given = Encoding.UTF8.GetBytes(code);
        var current = StepAt(now);
        for (var step = current - Tolerance; step <= current + Tolerance; step++)
        {
            if (step > lastUsedStep
                && CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(Code(secret, step))))
            {
                return step;
            }
        }

        return null;
    }

    /// <summary>Adresse à transformer en QR code.</summary>
    public static string Uri(ReadOnlySpan<byte> secret, string issuer, string account) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}"
        + $"?secret={Base32.Encode(secret)}&issuer={System.Uri.EscapeDataString(issuer)}"
        + $"&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
}
