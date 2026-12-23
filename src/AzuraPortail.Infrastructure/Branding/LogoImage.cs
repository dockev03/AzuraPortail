using SkiaSharp;

namespace AzuraPortail.Infrastructure.Branding;

public enum ImageError
{
    /// <summary>Ni PNG ni WebP, ou fichier abîmé.</summary>
    Invalid,

    /// <summary>Plus de 2 Mo, ou plus de 4096 pixels de côté.</summary>
    TooLarge,
}

public sealed record EncodedImage(string ContentType, byte[] Data);

/// <summary>
/// Un fichier envoyé est hostile : le type est établi par le décodage et seuls les pixels réencodés sont
/// gardés, sans métadonnées ni données cachées.
/// </summary>
public static class LogoImage
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public const int MaxSide = 4096;

    public const int IconSide = 64;

    public static (EncodedImage? Image, ImageError? Error) Reencode(byte[] file)
    {
        var (bitmap, format, error) = Decode(file);
        if (bitmap is null)
        {
            return (null, error);
        }

        using (bitmap)
        {
            var image = Encode(bitmap, format);

            // Un PNG à peine compressible peut grossir en repassant par le décodage.
            return image.Data.Length > 2 * MaxBytes ? (null, ImageError.TooLarge) : (image, null);
        }
    }

    /// <summary>Carré transparent de 64 pixels, proportions gardées.</summary>
    public static EncodedImage Icon(byte[] file)
    {
        var (bitmap, _, _) = Decode(file);
        using var source = bitmap ?? throw new InvalidOperationException("Image déjà validée devenue illisible.");
        using var icon = new SKBitmap(new SKImageInfo(IconSide, IconSide, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(icon))
        {
            canvas.Clear(SKColors.Transparent);
            var scale = Math.Min((float)IconSide / source.Width, (float)IconSide / source.Height);
            var (width, height) = (source.Width * scale, source.Height * scale);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(
                image,
                SKRect.Create((IconSide - width) / 2, (IconSide - height) / 2, width, height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        return Encode(icon, SKEncodedImageFormat.Png);
    }

    private static (SKBitmap? Bitmap, SKEncodedImageFormat Format, ImageError? Error) Decode(byte[] file)
    {
        if (file.Length > MaxBytes)
        {
            return (null, default, ImageError.TooLarge);
        }

        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
        {
            return (null, default, ImageError.Invalid);
        }

        // Dimensions lues dans l'en-tête : une « bombe » est refusée avant d'allouer ses pixels.
        if (codec.Info.Width > MaxSide || codec.Info.Height > MaxSide)
        {
            return (null, default, ImageError.TooLarge);
        }

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            return (null, default, ImageError.Invalid);
        }

        return (bitmap, codec.EncodedFormat, null);
    }

    private static EncodedImage Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 95);
        var type = format == SKEncodedImageFormat.Webp ? "image/webp" : "image/png";
        return new(type, encoded.ToArray());
    }
}
