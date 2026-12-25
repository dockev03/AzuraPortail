using System.Text;

namespace AzuraPortail.Core.Archive;

/// <summary>
/// Sépare le son des titres qu'Icecast glisse dans le flux tous les <c>icy-metaint</c> octets. Un titre vide
/// signale le fichier de repli : le flux continue alors que l'antenne est arrêtée (constaté sur la 0.24.3).
/// </summary>
public sealed class IcyDemuxer(int interval)
{
    private const string EmptyTitle = "StreamTitle='';";

    private readonly byte[] _text = new byte[255 * 16];
    private readonly int _interval = interval;
    private int _untilText = interval;
    private int _textLength = -1;
    private int _textRead;

    /// <summary>Nul tant qu'aucun titre n'est arrivé.</summary>
    public bool? TitleIsEmpty { get; private set; }

    public void Push(ReadOnlySpan<byte> chunk, AudioHandler onAudio)
    {
        if (_interval <= 0)
        {
            onAudio(chunk);
            return;
        }

        while (!chunk.IsEmpty)
        {
            if (_untilText > 0)
            {
                var audio = Math.Min(_untilText, chunk.Length);
                onAudio(chunk[..audio]);
                _untilText -= audio;
                chunk = chunk[audio..];
                continue;
            }

            if (_textLength < 0)
            {
                _textLength = chunk[0] * 16;
                _textRead = 0;
                chunk = chunk[1..];
            }

            var taken = Math.Min(_textLength - _textRead, chunk.Length);
            chunk[..taken].CopyTo(_text.AsSpan(_textRead));
            _textRead += taken;
            chunk = chunk[taken..];
            if (_textRead < _textLength)
            {
                return;
            }

            // Bloc de longueur nulle : le titre n'a pas changé.
            if (_textLength > 0)
            {
                TitleIsEmpty = Encoding.Latin1.GetString(_text, 0, _textLength)
                    .StartsWith(EmptyTitle, StringComparison.Ordinal);
            }

            _textLength = -1;
            _untilText = _interval;
        }
    }

    public delegate void AudioHandler(ReadOnlySpan<byte> audio);
}
