using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;

namespace AzuraPortail.Api;

/// <summary>
/// En-têtes de SECURITY.md, posés par l'API pour valoir quel que soit le serveur placé devant. HSTS est
/// réglé à part (<c>UseHsts</c>), sur les seuls appels en HTTPS.
/// </summary>
public static partial class SecurityHeaders
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, IFileProvider site)
    {
        var policy = ContentPolicy(Read(site.GetFileInfo("index.html")));
        return app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.ContentSecurityPolicy = policy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "same-origin";
                return Task.CompletedTask;
            });
            return next(context);
        });
    }

    /// <summary>
    /// Tout vient du portail. SvelteKit met un script en ligne dans la page : seule son empreinte est admise,
    /// recalculée à chaque démarrage. Les attributs <c>style</c> restent permis (barres, aperçu du thème).
    /// </summary>
    public static string ContentPolicy(string page)
    {
        var scripts = string.Concat(InlineScript().Matches(page).Select(match =>
            $" 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(match.Groups[1].Value)))}'"));
        return "default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'none'; form-action 'self'; "
            + $"script-src 'self'{scripts}; style-src 'self'; style-src-attr 'unsafe-inline'; "
            + "img-src 'self' data: blob:; media-src 'self' blob:";
    }

    private static string Read(IFileInfo file)
    {
        if (!file.Exists)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(file.CreateReadStream());
        // Le navigateur calcule l'empreinte après avoir normalisé les fins de ligne.
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    [GeneratedRegex(@"<script(?![^>]*\ssrc=)[^>]*>(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex InlineScript();
}
