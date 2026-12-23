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
        var (bitmap, format, _, error) = Decode(file);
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

    public const int PictureSide = 512;

    /// <summary>
    /// Image d'une émission : PNG, WebP ou JPEG (les photos de téléphone), remise droite, réduite à 512
    /// pixels de côté au plus et réencodée en WebP.
    /// </summary>
    public static (EncodedImage? Image, ImageError? Error) Picture(byte[] file)
    {
        var (bitmap, _, origin, error) = Decode(file, allowJpeg: true);
        if (bitmap is null)
        {
            return (null, error);
        }

        using (bitmap)
        {
            var swapped = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
                or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
            var scale = Math.Min(1f, (float)PictureSide / Math.Max(bitmap.Width, bitmap.Height));
            var (width, height) = (Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)));
            using var picture = new SKBitmap(new SKImageInfo(
                swapped ? height : width, swapped ? width : height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(picture))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.SetMatrix(Upright(origin, width, height));
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(
                    image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }

            return (Encode(picture, SKEncodedImageFormat.Webp), null);
        }
    }

    /// <summary>Orientation EXIF : passe des pixels enregistrés à l'image droite.</summary>
    private static SKMatrix Upright(SKEncodedOrigin origin, int width, int height) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, height, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, height, -1, 0, width, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    /// <summary>Carré transparent de 64 pixels, proportions gardées.</summary>
    public static EncodedImage Icon(byte[] file)
    {
        var (bitmap, _, _, _) = Decode(file);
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

    private static (SKBitmap? Bitmap, SKEncodedImageFormat Format, SKEncodedOrigin Origin, ImageError? Error) Decode(
        byte[] file, bool allowJpeg = false)
    {
        if (file.Length > MaxBytes)
        {
            return (null, default, default, ImageError.TooLarge);
        }

        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || !(codec.EncodedFormat is SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp
                || (allowJpeg && codec.EncodedFormat is SKEncodedImageFormat.Jpeg)))
        {
            return (null, default, default, ImageError.Invalid);
        }

        // Dimensions lues dans l'en-tête : une « bombe » est refusée avant d'allouer ses pixels.
        if (codec.Info.Width > MaxSide || codec.Info.Height > MaxSide)
        {
            return (null, default, default, ImageError.TooLarge);
        }

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            return (null, default, default, ImageError.Invalid);
        }

        return (bitmap, codec.EncodedFormat, codec.EncodedOrigin, null);
    }

    private static EncodedImage Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 95);
        var type = format == SKEncodedImageFormat.Webp ? "image/webp" : "image/png";
        return new(type, encoded.ToArray());
    }
}
