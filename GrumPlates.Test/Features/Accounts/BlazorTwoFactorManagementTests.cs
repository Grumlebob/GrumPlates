using System.Buffers.Binary;
using System.Security.Cryptography;
using GrumPlates.Test.TestSupport.Accounts;
using GrumPlates.Test.TestSupport.Integration;
using Microsoft.AspNetCore.Identity;
using ApplicationUser = GrumPlates.Features.Accounts.Identity.ApplicationUser;

namespace GrumPlates.Test.Features.Accounts;

[Collection(TestCollectionNames.StartupIntegration)]
[Trait("FrontendProfile", "BlazorAuto")]
public sealed class BlazorTwoFactorManagementTests
{
    private const string EnablePath = "/Account/Manage/EnableAuthenticator";
    private const string TwoFactorPath = "/Account/Manage/TwoFactorAuthentication";

    [Fact]
    public async Task AuthenticatorSetup_NeedsTheRightCodeAndThenGuardsTheNextSignIn()
    {
        await using var fixture = new RealCookieAccountFixture();
        await fixture.InitializeAsync();
        var account = await fixture.CreateUserAsync();
        using var client = fixture.CreateClient();
        using var login = await RealCookieAccountFixture.LoginAsync(client, account.Email, account.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var setupPage = await client.GetStringAsync(EnablePath);
        var key = await WithUserAsync(fixture, account.Id, (users, user) => users.GetAuthenticatorKeyAsync(user));
        Assert.NotNull(key);
        Assert.Contains($"secret={key}", WebUtility.HtmlDecode(setupPage), StringComparison.Ordinal);

        using var wrongCode = await RealCookieAccountFixture.SubmitFormAsync(
            client, EnablePath, "send-code", ("Input.Code", WrongCode(key)));
        Assert.Contains("Verification code is invalid", await wrongCode.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await WithUserAsync(fixture, account.Id, (users, user) => users.GetTwoFactorEnabledAsync(user)));

        using var rightCode = await RealCookieAccountFixture.SubmitFormAsync(
            client, EnablePath, "send-code", ("Input.Code", CurrentCode(key)));
        var recoveryPage = await rightCode.Content.ReadAsStringAsync();
        Assert.Equal(10, recoveryPage.Split("class=\"recovery-code\"").Length - 1);
        Assert.True(await WithUserAsync(fixture, account.Id, (users, user) => users.GetTwoFactorEnabledAsync(user)));

        // Setting up a new phone must not replace the recovery codes that the user already stored.
        using var secondSetup = await RealCookieAccountFixture.SubmitFormAsync(
            client, EnablePath, "send-code", ("Input.Code", CurrentCode(key)));
        Assert.Equal(HttpStatusCode.Redirect, secondSetup.StatusCode);
        var recoveryCode = recoveryPage.Split("class=\"recovery-code\">")[1].Split('<')[0];
        Assert.True(await WithUserAsync(fixture, account.Id, async (users, user) =>
            (await users.RedeemTwoFactorRecoveryCodeAsync(user, WebUtility.HtmlDecode(recoveryCode))).Succeeded));

        await RealCookieAccountFixture.LogoutAsync(client);
        Assert.False(await SignInWithPasswordAsync(client, account));
        await EnterCodeAsync(client, key, rememberMachine: false);
        Assert.Equal(account.Id, (await RealCookieAccountFixture.ReadSessionAsync(client)).User?.Id);
    }

    [Fact]
    public async Task ForgetBrowser_AsksForTheCodeAgain()
    {
        await using var fixture = new RealCookieAccountFixture();
        await fixture.InitializeAsync();
        var account = await fixture.CreateUserAsync();
        var key = await EnableTwoFactorAsync(fixture, account.Id, recoveryCodes: 10);
        using var client = fixture.CreateClient();
        Assert.False(await SignInWithPasswordAsync(client, account));
        await EnterCodeAsync(client, key, rememberMachine: true);
        await RealCookieAccountFixture.LogoutAsync(client);
        Assert.True(await SignInWithPasswordAsync(client, account));

        using var forget = await RealCookieAccountFixture.SubmitFormAsync(client, TwoFactorPath, "forget-browser");

        Assert.Equal(HttpStatusCode.Redirect, forget.StatusCode);
        Assert.Contains("has been forgotten", await client.GetStringAsync(forget.Headers.Location), StringComparison.Ordinal);
        await RealCookieAccountFixture.LogoutAsync(client);
        Assert.False(await SignInWithPasswordAsync(client, account));
    }

    [Theory]
    [InlineData(0, "You have no recovery codes left.")]
    [InlineData(1, "You have 1 recovery code left.")]
    [InlineData(3, "You have 3 recovery codes left.")]
    [InlineData(4, null)]
    public async Task TwoFactorPage_WarnsBeforeTheRecoveryCodesRunOut(int codesLeft, string? warning)
    {
        await using var fixture = new RealCookieAccountFixture();
        await fixture.InitializeAsync();
        var account = await fixture.CreateUserAsync();
        var key = await EnableTwoFactorAsync(fixture, account.Id, codesLeft);
        using var client = fixture.CreateClient();
        Assert.False(await SignInWithPasswordAsync(client, account));
        await EnterCodeAsync(client, key, rememberMachine: false);

        var page = await client.GetStringAsync(TwoFactorPath);

        Assert.Contains("Disable 2FA", page, StringComparison.Ordinal);
        if (warning is null) Assert.DoesNotContain("left.", page, StringComparison.Ordinal);
        else Assert.Contains(warning, page, StringComparison.Ordinal);
    }

    /// <summary>Returns whether the password alone was enough.</summary>
    private static async Task<bool> SignInWithPasswordAsync(HttpClient client, (string Id, string Email, string Password) account)
    {
        using var response = await RealCookieAccountFixture.SubmitFormAsync(
            client, "/Account/Login", "login", ("Input.Email", account.Email), ("Input.Password", account.Password));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var signedIn = (await RealCookieAccountFixture.ReadSessionAsync(client)).User?.Id == account.Id;
        Assert.Equal(!signedIn, response.Headers.Location?.OriginalString.Contains("/Account/LoginWith2fa", StringComparison.Ordinal));
        return signedIn;
    }

    private static async Task EnterCodeAsync(HttpClient client, string key, bool rememberMachine)
    {
        using var response = await RealCookieAccountFixture.SubmitFormAsync(
            client, "/Account/LoginWith2fa", "login-with-2fa",
            ("Input.TwoFactorCode", CurrentCode(key)), ("Input.RememberMachine", rememberMachine ? "true" : "false"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static Task<string> EnableTwoFactorAsync(RealCookieAccountFixture fixture, string userId, int recoveryCodes) =>
        WithUserAsync(fixture, userId, async (users, user) =>
        {
            Assert.True((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
            Assert.True((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
            await users.GenerateNewTwoFactorRecoveryCodesAsync(user, recoveryCodes);
            return (await users.GetAuthenticatorKeyAsync(user))!;
        });

    private static async Task<T> WithUserAsync<T>(
        RealCookieAccountFixture fixture, string userId, Func<UserManager<ApplicationUser>, ApplicationUser, Task<T>> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId);
        Assert.NotNull(user);
        return await action(users, user);
    }

    private static string CurrentCode(string key) => Code(key, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);

    // Identity accepts a few 30-second steps around the current one, so take a code that none of them has.
    private static string WrongCode(string key)
    {
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var accepted = Enumerable.Range(-5, 11).Select(offset => Code(key, step + offset)).ToHashSet();
        return Enumerable.Range(0, 100).Select(value => $"{value:D6}").First(code => !accepted.Contains(code));
    }

    // The time-based code of RFC 6238, as an authenticator app calculates it.
    private static string Code(string base32Key, long step)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(base32Key.Select(letter => Convert.ToString(alphabet.IndexOf(letter), 2).PadLeft(5, '0')));
        var key = bits.Chunk(8).Where(chunk => chunk.Length == 8).Select(chunk => Convert.ToByte(new string(chunk), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(key, counter);
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0x0F)) & 0x7FFFFFFF;
        return $"{number % 1_000_000:D6}";
    }
}
