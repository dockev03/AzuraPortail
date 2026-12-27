using System.Net;
using System.Net.Sockets;
using System.Text;
using AzuraPortail.Infrastructure.Mail;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Mail;

public sealed class SmtpMailSenderTests
{
    private static readonly OutgoingMail _mail =
        new("a@example.test", "Zoé", "Ma Radio", "Ma Radio : essai", "Bonjour\nà toi");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Speaks_smtp()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeAsync(listener);

        await Sender(Settings(((IPEndPoint)listener.LocalEndpoint).Port)).SendAsync(_mail, Token);

        var received = await server;
        Assert.Contains("RCPT TO:<a@example.test>", received, StringComparison.Ordinal);
        Assert.Contains("MAIL FROM:<portail@example.test>", received, StringComparison.Ordinal);
        Assert.Contains("Content-Type: text/plain; charset=utf-8", received, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sends_an_attachment_next_to_the_text()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeAsync(listener);
        var mail = _mail with { Attachment = new("rapport.pdf", "application/pdf", "%PDF-1.4"u8.ToArray()) };

        await Sender(Settings(((IPEndPoint)listener.LocalEndpoint).Port)).SendAsync(mail, Token);

        var received = await server;
        Assert.Contains("Content-Type: multipart/mixed", received, StringComparison.Ordinal);
        Assert.Contains("filename=rapport.pdf", received, StringComparison.Ordinal);
        Assert.Contains("JVBERi0xLjQ=", received, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Never_sends_a_password_in_clear()
    {
        var settings = Settings(25);
        settings.User = "portail";

        await Assert.ThrowsAsync<InvalidOperationException>(() => Sender(settings).SendAsync(_mail, Token));
    }

    [Fact]
    public async Task Says_when_it_is_not_configured() =>
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Sender(new MailOptions()).SendAsync(_mail, Token));

    private static SmtpMailSender Sender(MailOptions settings) => new(Options.Create(settings));

    private static MailOptions Settings(int port) => new()
    {
        Host = "127.0.0.1",
        Port = port,
        Security = SmtpSecurity.None,
        From = "portail@example.test",
    };

    // Le strict nécessaire du protocole ; renvoie tout ce que le client a écrit.
    private static async Task<string> ServeAsync(TcpListener listener)
    {
        using var client = await listener.AcceptTcpClientAsync(Token);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        await using var writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\r\n" };
        var received = new StringBuilder();
        await writer.WriteLineAsync("220 test");
        var inData = false;
        while (await reader.ReadLineAsync(Token) is { } line)
        {
            received.AppendLine(line);
            if (inData)
            {
                if (line == ".")
                {
                    inData = false;
                    await writer.WriteLineAsync("250 ok");
                }

                continue;
            }

            if (line == "QUIT")
            {
                await writer.WriteLineAsync("221 bye");
                break;
            }

            inData = line == "DATA";
            await writer.WriteLineAsync(inData ? "354 go" : "250 ok");
        }

        return received.ToString();
    }
}
