using AzuraPortail.Core.Audio;

namespace AzuraPortail.Api;

/// <summary>Corps de requête binaire.</summary>
public static class RequestBody
{
    /// <summary>Plafond de tout corps de requête : un morceau d'envoi et une marge.</summary>
    public const long MaxBytes = AudioRules.ChunkBytes + 1024 * 1024;

    /// <summary>Routes ouvertes sans session : quelques champs courts.</summary>
    public const long AnonymousMaxBytes = 4 * 1024;

    /// <summary>Lit au plus la taille permise : nul au-delà.</summary>
    public static async Task<byte[]?> ReadAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[maxBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(
            buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        return length > maxBytes ? null : buffer[..length];
    }
}
