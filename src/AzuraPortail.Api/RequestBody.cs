namespace AzuraPortail.Api;

/// <summary>Corps de requête binaire.</summary>
public static class RequestBody
{
    /// <summary>Lit au plus la taille permise : nul au-delà.</summary>
    public static async Task<byte[]?> ReadAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[maxBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(
            buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        return length > maxBytes ? null : buffer[..length];
    }
}
