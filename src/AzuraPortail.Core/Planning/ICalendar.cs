using System.Globalization;
using System.Text;

namespace AzuraPortail.Core.Planning;

/// <summary>Un événement : des instants, ou des jours entiers (fin comprise).</summary>
public sealed record CalendarEvent(
    string Uid,
    string Summary,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool AllDay = false);

/// <summary>Écrit un flux iCalendar (RFC 5545). Les instants sont en UTC : aucun fuseau à décrire.</summary>
public static class ICalendar
{
    private const int MaxLineBytes = 75;

    public static string Write(string name, IReadOnlyList<CalendarEvent> events, DateTimeOffset now)
    {
        var text = new StringBuilder();
        Line(text, "BEGIN:VCALENDAR");
        Line(text, "VERSION:2.0");
        Line(text, "PRODID:-//AzuraPortail//Planning//FR");
        Line(text, "CALSCALE:GREGORIAN");
        Line(text, "X-WR-CALNAME:" + Escape(name));
        foreach (var item in events)
        {
            Line(text, "BEGIN:VEVENT");
            Line(text, "UID:" + item.Uid);
            Line(text, "DTSTAMP:" + Instant(now));
            if (item.AllDay)
            {
                Line(text, "DTSTART;VALUE=DATE:" + Day(item.Start));
                Line(text, "DTEND;VALUE=DATE:" + Day(item.End.AddDays(1)));
            }
            else
            {
                Line(text, "DTSTART:" + Instant(item.Start));
                Line(text, "DTEND:" + Instant(item.End));
            }

            Line(text, "SUMMARY:" + Escape(item.Summary));
            Line(text, "END:VEVENT");
        }

        Line(text, "END:VCALENDAR");
        return text.ToString();
    }

    private static string Instant(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>Un texte saisi ne doit ouvrir ni ligne ni propriété.</summary>
    private static string Escape(string value) => new StringBuilder(value)
        .Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
        .Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n")
        .ToString();

    /// <summary>Lignes de 75 octets au plus, sans couper un caractère.</summary>
    private static void Line(StringBuilder text, string content)
    {
        var bytes = 0;
        foreach (var rune in content.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxLineBytes)
            {
                text.Append("\r\n ");
                bytes = 1;
            }

            text.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }

        text.Append("\r\n");
    }
}
