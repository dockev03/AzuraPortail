using System.Text;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Archive;

public sealed class ArchiveRulesTests
{
    [Fact]
    public void Readable_periods_start_and_end_on_sound_and_are_always_accepted()
    {
        var zero = new DateTimeOffset(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);
        ArchiveSpan Span(double from, double to) => new(zero.AddSeconds(from), zero.AddSeconds(to));
        ArchiveSpan[] files = [Span(0, 100), Span(100.6, 200), Span(230, 300)];

        Assert.Equal([Span(0, 200), Span(230, 300)], ArchiveRules.Readable(files, Span(0, 300)));
        // La période voulue commence dans le micro-écart, ou n'est que lui.
        Assert.Equal([Span(100.6, 200)], ArchiveRules.Readable(files, Span(100.2, 210)));
        Assert.Empty(ArchiveRules.Readable(files, Span(100.1, 100.5)));

        var sources = files.Select(f => new ArchiveSource(Guid.NewGuid(), f.Start, f.End)).ToList();
        foreach (var wanted in new[] { Span(0, 300), Span(100.2, 210), Span(99.9, 101), Span(50, 250) })
        {
            Assert.All(ArchiveRules.Readable(files, wanted), s => Assert.NotNull(ArchiveRules.Cover(sources, s)));
        }
    }

    private static readonly DateTimeOffset _noon = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static ArchiveSource Source(double from, double to) =>
        new(Guid.NewGuid(), _noon.AddSeconds(from), _noon.AddSeconds(to));

    private static ArchiveSpan Span(double from, double to) => new(_noon.AddSeconds(from), _noon.AddSeconds(to));

    [Fact]
    public void Two_files_that_follow_each_other_are_joined_without_losing_sound()
    {
        // Le second est daté 0,5 s trop tôt : simple imprécision, ses premières trames comptent.
        ArchiveSource[] files = [Source(0, 100), Source(99.5, 200)];

        var parts = ArchiveRules.Cover(files, Span(90, 120))!;

        Assert.Equal(
            [
                new ArchivePart(files[0].Id, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(100)),
                new ArchivePart(files[1].Id, TimeSpan.Zero, TimeSpan.FromSeconds(20.5)),
            ],
            parts);
    }

    [Theory]
    [InlineData(90, 120)] // À cheval sur le trou.
    [InlineData(-5, 20)] // Avant le premier fichier.
    [InlineData(150, 250)] // Au-delà de ce qui est écrit.
    [InlineData(101, 104)] // Entièrement dans le trou.
    public void An_extract_never_crosses_a_gap(double from, double to) =>
        Assert.Null(ArchiveRules.Cover([Source(0, 100), Source(105, 200)], Span(from, to)));

    [Fact]
    public void Touching_periods_are_merged_and_empty_ones_dropped() => Assert.Equal(
        [Span(0, 30), Span(40, 50)],
        ArchiveRules.Merge([Span(40, 50), Span(10, 30), Span(0, 10), Span(5, 8), Span(60, 60), Span(90, 80)]));

    [Theory]
    [InlineData(0, 3600)]
    [InlineData(1800, 3600)]
    [InlineData(-0.4, 3600)] // Daté juste avant l'heure ronde : pas de fichier d'une demi-seconde.
    public void A_file_ends_on_the_next_full_hour(double start, double cut) =>
        Assert.Equal(_noon.AddSeconds(cut), ArchiveRules.CutAfter(_noon.AddSeconds(start)));

    [Theory]
    [InlineData("2026-10-25", 25)]
    [InlineData("2026-03-29", 23)]
    public void Every_real_hour_of_a_clock_change_has_its_own_file(string date, int hours)
    {
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var day = clock.DayOf(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        var starts = new HashSet<DateTimeOffset>();
        for (var at = day.StartUtc; at < day.EndUtc; at = ArchiveRules.CutAfter(at))
        {
            Assert.True(starts.Add(at));
        }

        Assert.Equal(hours, starts.Count);
    }
}

public sealed class Mp3Tests
{
    [Theory]
    [InlineData(0xFB, 0x90, 417, 1152, 44100)] // MPEG 1, 128 kbit/s
    [InlineData(0xFB, 0x92, 418, 1152, 44100)] // avec bourrage
    [InlineData(0xFB, 0xB0, 626, 1152, 44100)] // 192 kbit/s
    [InlineData(0xF3, 0x80, 208, 576, 22050)] // MPEG 2, 64 kbit/s
    public void Reads_a_frame_header(byte second, byte third, int length, int samples, int rate) =>
        Assert.Equal(new Mp3Header(length, samples, rate), Mp3Header.Read([0xFF, second, third, 0]));

    [Theory]
    [InlineData(0xFF, 0xFD, 0x90)] // Couche II
    [InlineData(0xFF, 0xFB, 0xF0)] // Débit interdit
    [InlineData(0xFF, 0xFB, 0x9C)] // Fréquence réservée
    [InlineData(0x49, 0x44, 0x33)]
    public void Refuses_anything_else(byte first, byte second, byte third) =>
        Assert.Null(Mp3Header.Read([first, second, third, 0]));

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(5000)]
    public void Splits_the_same_frames_whatever_the_packets(int packet)
    {
        // Pris en route : une fin de trame et un faux début avant la première vraie trame.
        byte[] stream = [1, 2, 0xFF, 0xFB, 0x90, 7, .. Enumerable.Range(0, 10).SelectMany(_ => Frame())];
        var splitter = new Mp3Splitter();
        var frames = new List<int>();

        foreach (var chunk in stream.Chunk(packet))
        {
            splitter.Push(chunk, (frame, _) => frames.Add(frame.Length));
        }

        // La dernière attend l'en-tête de la suivante.
        Assert.Equal(Enumerable.Repeat(417, 9), frames);
    }

    private static byte[] Frame()
    {
        var frame = new byte[417];
        (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
        return frame;
    }
}

public sealed class IcyDemuxerTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1000)]
    public void Titles_are_removed_from_the_sound(int packet)
    {
        byte[] stream = [.. "abcd"u8, .. Text("StreamTitle='Un titre';"), .. "efgh"u8, 0, .. "ijkl"u8, .. Text("StreamTitle='';"), .. "mn"u8];
        var icy = new IcyDemuxer(4);
        var sound = new StringBuilder();
        var titles = new List<bool?>();

        foreach (var chunk in stream.Chunk(packet))
        {
            icy.Push(chunk, audio => sound.Append(Encoding.ASCII.GetString(audio)));
            titles.Add(icy.TitleIsEmpty);
        }

        Assert.Equal("abcdefghijklmn", sound.ToString());
        Assert.True(titles[^1]);
        if (packet == 1)
        {
            Assert.Equal([null, false, true], titles.Distinct());
        }
    }

    [Fact]
    public void A_server_without_titles_sends_only_sound()
    {
        var icy = new IcyDemuxer(0);
        var length = 0;
        icy.Push(new byte[300], audio => length += audio.Length);

        Assert.Equal(300, length);
        Assert.Null(icy.TitleIsEmpty);
    }

    private static byte[] Text(string text)
    {
        var blocks = (text.Length + 15) / 16;
        return [(byte)blocks, .. Encoding.ASCII.GetBytes(text.PadRight(blocks * 16, '\0'))];
    }
}
