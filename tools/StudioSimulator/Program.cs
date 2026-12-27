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
            if (pairing.Kind == "antenna_live")
            {
                await SyncAsync(studio);
            }
            else
            {
                await studio.PutEncoderStateAsync(CancellationToken.None);
                Console.WriteLine("État de l'encodeur envoyé.");
            }

            return 0;
        }
        catch (Exception error) when (error is StudioApiException or HttpRequestException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    /// <summary>Un passage complet : plan, copies vérifiées, état hors direct. Aucun passage n'est inventé.</summary>
    private static async Task SyncAsync(StudioClient studio)
    {
        await studio.SyncPlanAsync(CancellationToken.None);
        Console.WriteLine($"Plan : révision {studio.Plan!.Revision}, {studio.Plan.Items.Count} élément(s)");
        foreach (var item in studio.Plan.Items)
        {
            Console.WriteLine($"  {item.DueAt:u} {item.Kind} {item.Label}");
            foreach (var sound in item.Media)
            {
                var copied = await studio.CopyAsync(sound, CancellationToken.None);
                Console.WriteLine($"    {sound.Title} : {(copied ? "copié" : "empreinte fausse")}");
            }
        }

        var hello = await studio.HelloAsync(CancellationToken.None);
        var rundowns = await studio.RundownsAsync(
            DateOnly.FromDateTime(hello.ServerTime.UtcDateTime), CancellationToken.None);
        foreach (var rundown in rundowns.Rundowns)
        {
            Console.WriteLine($"Conducteur {rundown.Show} {rundown.Start:u}, {rundown.Lines.Count} ligne(s)");
            foreach (var line in rundown.Lines)
            {
                Console.WriteLine($"  {line.Start:u} {line.Type} {line.Label}");
                if (line.Sound is { } sound)
                {
                    var copied = await studio.CopyAsync(sound.Id, sound.Sha256, CancellationToken.None);
                    Console.WriteLine($"    {(copied ? "copié" : "empreinte fausse")}");
                }
            }
        }

        foreach (var message in (await studio.InboxAsync(CancellationToken.None)).Messages)
        {
            Console.WriteLine($"Alerte {message.Change} : {message.Label}, prévu {message.DueAt:u}");
        }

        await studio.PutStateAsync(live: false, CancellationToken.None);
    }
}
