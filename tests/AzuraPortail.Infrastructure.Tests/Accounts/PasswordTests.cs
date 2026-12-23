using System.Text;
using AzuraPortail.Infrastructure.Accounts;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Accounts;

public sealed class PasswordTests
{
    private const string Email = "camille.martin@example.test";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hash_is_argon2id_salted_and_verifiable()
    {
        using var hasher = new PasswordHasher();

        var first = await hasher.HashAsync("Grille-du-matin-42", Token);
        var second = await hasher.HashAsync("Grille-du-matin-42", Token);

        Assert.StartsWith("$argon2id$v=19$m=65536,t=3,p=1$", first, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        Assert.True(await hasher.VerifyAsync(first, "Grille-du-matin-42", Token));
        Assert.False(await hasher.VerifyAsync(first, "grille-du-matin-42", Token));
        Assert.False(await hasher.VerifyAsync(null, "Grille-du-matin-42", Token));
    }

    /// <summary>Empreinte produite par l'implémentation de référence (libargon2), avec d'autres paramètres.</summary>
    [Fact]
    public async Task Older_parameters_stay_readable()
    {
        using var hasher = new PasswordHasher();
        const string reference =
            "$argon2id$v=19$m=65536,t=2,p=1$c29tZXNhbHQxMjM0NTY3OA==$Hmk49RH516iPHGpKSdRGaFzi4/WOzzNeB5UJIKAgHbs=";

        Assert.True(await hasher.VerifyAsync(reference, "password", Token));
    }

    [Fact]
    public async Task Accents_match_whatever_the_keyboard_sends()
    {
        using var hasher = new PasswordHasher();
        var hash = await hasher.HashAsync("Été à la radio 7".Normalize(NormalizationForm.FormC), Token);

        Assert.True(await hasher.VerifyAsync(hash, "Été à la radio 7".Normalize(NormalizationForm.FormD), Token));
    }

    [Theory]
    [InlineData("Grille-du-matin-42")]
    [InlineData("trois chats dorment ici")]
    [InlineData("k7#Vq9!xLm2$")]
    public void Accepts(string password) => Assert.True(PasswordPolicy.IsAcceptable(password, Email));

    [Theory]
    [InlineData("Court-1234!")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    [InlineData("836194027561")]
    [InlineData("motdepasse2026")]
    [InlineData("M0tDeP@sse2026!")]
    [InlineData("Password1234!")]
    [InlineData("azertyuiop123")]
    [InlineData("Radio-2026-!!")]
    [InlineData("Chaise12Chaise12")]
    [InlineData("camille.martin")]
    [InlineData("camille.martin@example.test")]
    public void Refuses(string password) => Assert.False(PasswordPolicy.IsAcceptable(password, Email));

    [Fact]
    public void Refuses_an_oversized_password() =>
        Assert.False(PasswordPolicy.IsAcceptable(
            string.Concat(Enumerable.Range(0, 100).Select(i => $"{i:000}-")), Email));
}
