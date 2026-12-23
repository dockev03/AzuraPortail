using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace AzuraPortail.Api.Accounts;

/// <summary>
/// Limite les tentatives par compte et par adresse, sur 15 minutes. En mémoire : l'API tourne en un
/// seul exemplaire. Une tentative est comptée avant le contrôle, pour tenir face à des envois simultanés.
/// </summary>
public sealed class LoginThrottle(TimeProvider timeProvider)
{
    public const int MaxPerAccount = 10;

    public const int MaxPerAddress = 50;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private const int PruneThreshold = 10_000;

    private readonly ConcurrentDictionary<string, Counter> _counters = new(StringComparer.Ordinal);

    public bool TryEnterAddress(IPAddress? address) => TryEnter(AddressKey(address), MaxPerAddress);

    public bool TryEnterAccount(string normalizedEmail) => TryEnter(AccountKey(normalizedEmail), MaxPerAccount);

    /// <summary>Connexion réussie : le compte repart de zéro, pas l'adresse.</summary>
    public void Reset(string normalizedEmail) => _counters.TryRemove(AccountKey(normalizedEmail), out _);

    private bool TryEnter(string key, int limit)
    {
        var now = timeProvider.GetUtcNow();
        if (_counters.Count > PruneThreshold)
        {
            foreach (var expired in _counters.Where(pair => pair.Value.EndsAt <= now))
            {
                _counters.TryRemove(expired);
            }
        }

        var counter = _counters.AddOrUpdate(
            key,
            _ => new Counter(1, now + Window),
            (_, current) => current.EndsAt <= now
                ? new Counter(1, now + Window)
                : current with { Count = Math.Min(current.Count + 1, limit + 1) });
        return counter.Count <= limit;
    }

    private static string AccountKey(string normalizedEmail) => "account:" + normalizedEmail;

    // En IPv6, une même personne dispose de tout un /64.
    private static string AddressKey(IPAddress? address)
    {
        if (address is { IsIPv4MappedToIPv6: true })
        {
            address = address.MapToIPv4();
        }

        return "address:" + (address is { AddressFamily: AddressFamily.InterNetworkV6 }
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address?.ToString());
    }

    private readonly record struct Counter(int Count, DateTimeOffset EndsAt);
}
