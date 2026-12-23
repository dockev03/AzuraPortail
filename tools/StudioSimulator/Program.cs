namespace AzuraPortail.StudioSimulator;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is not [var url, var code] || !Uri.TryCreate(url, UriKind.Absolute, out var portal))
        {
            Console.Error.WriteLine("Usage : StudioSimulator <adresse du portail> <code d'association>");
            return 2;
        }

        using var http = new HttpClient { BaseAddress = portal };
        var studio = new StudioClient(http);
        try
        {
            // Le jeton reste en mémoire : il n'est ni affiché ni écrit.
            var pairing = await studio.PairAsync(code, "simulateur", CancellationToken.None);
            var hello = await studio.HelloAsync(CancellationToken.None);
            Console.WriteLine($"Associé : {pairing.Name} ({pairing.Kind})");
            Console.WriteLine($"Station : {hello.StationName}, portail {hello.Version}, heure {hello.ServerTime:O}");
            return 0;
        }
        catch (Exception error) when (error is StudioApiException or HttpRequestException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
