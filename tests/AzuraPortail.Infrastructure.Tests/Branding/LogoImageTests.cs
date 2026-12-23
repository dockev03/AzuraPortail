using AzuraPortail.Infrastructure.Branding;
using SkiaSharp;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Branding;

public sealed class LogoImageTests
{
    private static byte[] Image(SKEncodedImageFormat format, int width = 200, int height = 100)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, "image/png")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp")]
    public void Png_and_webp_are_reencoded_in_their_own_format(SKEncodedImageFormat format, string type)
    {
        var (image, error) = LogoImage.Reencode(Image(format));

        Assert.Null(error);
        Assert.Equal(type, image!.ContentType);
    }

    [Fact]
    public void Data_hidden_after_the_image_is_dropped()
    {
        byte[] file = [.. Image(SKEncodedImageFormat.Png), .. "<script>alert(1)</script>"u8];

        var (image, _) = LogoImage.Reencode(file);

        Assert.True(image!.Data.AsSpan().IndexOf("<script>"u8) < 0);
    }

    [Fact]
    public void Other_formats_are_refused_whatever_their_name()
    {
        Assert.Equal(ImageError.Invalid, LogoImage.Reencode(Image(SKEncodedImageFormat.Jpeg)).Error);
        Assert.Equal(ImageError.Invalid, LogoImage.Reencode("<svg xmlns='x'/>"u8.ToArray()).Error);
        Assert.Equal(ImageError.Invalid, LogoImage.Reencode([]).Error);
    }

    [Fact]
    public void Truncated_file_is_refused() =>
        Assert.Equal(ImageError.Invalid, LogoImage.Reencode(Image(SKEncodedImageFormat.Png)[..60]).Error);

    [Fact]
    public void Oversized_files_and_dimensions_are_refused()
    {
        Assert.Equal(ImageError.TooLarge, LogoImage.Reencode(new byte[LogoImage.MaxBytes + 1]).Error);
        Assert.Equal(ImageError.TooLarge,
            LogoImage.Reencode(Image(SKEncodedImageFormat.Png, LogoImage.MaxSide + 1, 1)).Error);
    }

    [Fact]
    public void Tab_icon_is_a_square_png()
    {
        var icon = LogoImage.Icon(Image(SKEncodedImageFormat.Webp));

        using var bitmap = SKBitmap.Decode(icon.Data);
        Assert.Equal("image/png", icon.ContentType);
        Assert.Equal((LogoImage.IconSide, LogoImage.IconSide), (bitmap.Width, bitmap.Height));
        Assert.Equal(0, bitmap.GetPixel(32, 0).Alpha); // Proportions gardées : bandes transparentes.
        Assert.Equal(255, bitmap.GetPixel(32, 32).Alpha);
    }
}
