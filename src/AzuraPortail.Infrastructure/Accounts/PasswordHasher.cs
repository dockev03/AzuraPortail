using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Argon2id : 64 Mio, 3 passes. Les paramètres sont stockés avec chaque empreinte.</summary>
public sealed class PasswordHasher : IDisposable
{
    private const int MemoryKib = 65536;
    private const int Passes = 3;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    // Chaque calcul occupe 64 Mio : au-delà, les suivants attendent.
    private readonly SemaphoreSlim _slots = new(4);

    // Sert à répondre dans le même temps quand le compte n'existe pas.
    private readonly string _decoy = Format(
        MemoryKib, Passes, RandomNumberGenerator.GetBytes(SaltSize), RandomNumberGenerator.GetBytes(KeySize));

    public async Task<string> HashAsync(string password, CancellationToken cancellationToken)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = await DeriveAsync(password, salt, MemoryKib, Passes, KeySize, cancellationToken);
        return Format(MemoryKib, Passes, salt, key);
    }

    /// <summary>Sans empreinte, fait le même travail puis renvoie false.</summary>
    public async Task<bool> VerifyAsync(string? hash, string password, CancellationToken cancellationToken)
    {
        var (memory, passes, salt, expected) = Parse(hash ?? _decoy);
        var actual = await DeriveAsync(password, salt, memory, passes, expected.Length, cancellationToken);
        return CryptographicOperations.FixedTimeEquals(actual, expected) && hash is not null;
    }

    public void Dispose() => _slots.Dispose();

    private async Task<byte[]> DeriveAsync(
        string password,
        byte[] salt,
        int memoryKib,
        int passes,
        int size,
        CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            var algorithm = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
            {
                DegreeOfParallelism = 1,
                MemorySize = memoryKib,
                NumberOfPasses = passes,
            });
            // Un même mot de passe peut être saisi sous deux formes Unicode selon le système.
            var bytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
            return await Task.Run(() => algorithm.DeriveBytes(bytes, salt, size), cancellationToken);
        }
        finally
        {
            _slots.Release();
        }
    }

    private static string Format(int memoryKib, int passes, byte[] salt, byte[] key) =>
        FormattableString.Invariant(
            $"$argon2id$v=19$m={memoryKib},t={passes},p=1${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}");

    private static (int MemoryKib, int Passes, byte[] Salt, byte[] Key) Parse(string hash)
    {
        var parts = hash.Split('$');
        if (parts is not ["", "argon2id", "v=19", var parameters, var salt, var key]
            || parameters.Split(',') is not [['m', '=', .. var memory], ['t', '=', .. var passes], "p=1"])
        {
            throw new FormatException("Empreinte de mot de passe illisible.");
        }

        return (
            int.Parse(memory, System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(passes, System.Globalization.CultureInfo.InvariantCulture),
            Convert.FromBase64String(salt),
            Convert.FromBase64String(key));
    }
}
