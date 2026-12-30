using System.Buffers.Text;
using System.Security.Cryptography;
using GrumPlates.Test.TestSupport.Accounts;
using GrumPlates.Test.TestSupport.Integration;
using Microsoft.AspNetCore.Identity;
using ApplicationUser = GrumPlates.Features.Accounts.Identity.ApplicationUser;

namespace GrumPlates.Test.Features.Accounts;

[Collection(TestCollectionNames.StartupIntegration)]
[Trait("FrontendProfile", "BlazorAuto")]
public sealed class BlazorPasskeyManagementTests
{
    private const string PasskeysPath = "/Account/Manage/Passkeys";

    [Theory]
    [InlineData("Input.Error", "No passkey was provided by the authenticator.", "Error: No passkey was provided by the authenticator.")]
    [InlineData("Input.CredentialJson", "", "Error: The browser did not provide a passkey.")]
    [InlineData("Input.CredentialJson", "{}", "Error: Could not add the passkey.")]
    public async Task FailedPasskeyCreation_ExplainsWhyAndAddsNothing(string field, string value, string message)
    {
        await using var fixture = new RealCookieAccountFixture();
        await fixture.InitializeAsync();
        var (userId, client) = await SignInAsync(fixture);
        using (client)
        {
            // The browser asks for the creation options before it shows its passkey prompt.
            using var start = new HttpRequestMessage(HttpMethod.Post, "/Account/PasskeyCreationOptions") { Content = new FormUrlEncodedContent([]) };
            start.Headers.Add("X-CSRF-TOKEN", (await RealCookieAccountFixture.ReadSessionAsync(client)).CsrfToken);
            using var options = await client.SendAsync(start);
            Assert.Equal(HttpStatusCode.OK, options.StatusCode);

            using var response = await RealCookieAccountFixture.SubmitFormAsync(client, PasskeysPath, "add-passkey", (field, value));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var page = WebUtility.HtmlDecode(await client.GetStringAsync(response.Headers.Location));
            Assert.Contains(message, page, StringComparison.Ordinal);
            Assert.Contains("No passkeys are registered.", page, StringComparison.Ordinal);
            Assert.Empty(await ReadPasskeysAsync(fixture, userId));
        }
    }

    [Fact]
    public async Task DeletePasskey_RemovesTheChosenOneAndNeverAnotherUsers()
    {
        await using var fixture = new RealCookieAccountFixture();
        await fixture.InitializeAsync();
        var (userId, client) = await SignInAsync(fixture);
        using (client)
        {
            var otherUserId = (await fixture.CreateUserAsync()).Id;
            var kept = await AddPasskeyAsync(fixture, userId, "Laptop");
            var removed = await AddPasskeyAsync(fixture, userId, "Old phone");
            var foreign = await AddPasskeyAsync(fixture, otherUserId, "Someone else's key");

            foreach (var credentialId in new[] { foreign, "not base64!" })
            {
                // The page has no form for these IDs, so send them through the form of the user's own passkey.
                using var refused = await DeleteAsync(client, ownForm: kept, credentialId);
            }
            Assert.Equal([kept, removed], await ReadPasskeysAsync(fixture, userId));
            Assert.Equal([foreign], await ReadPasskeysAsync(fixture, otherUserId));

            using var deleted = await DeleteAsync(client, ownForm: removed, removed);
            var page = await client.GetStringAsync(deleted.Headers.Location);
            Assert.Contains("Passkey deleted successfully.", page, StringComparison.Ordinal);
            Assert.Contains("Laptop", page, StringComparison.Ordinal);
            Assert.DoesNotContain("Old phone", page, StringComparison.Ordinal);
            Assert.Equal([kept], await ReadPasskeysAsync(fixture, userId));
        }
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string ownForm, string credentialId)
    {
        var response = await RealCookieAccountFixture.SubmitFormAsync(
            client, PasskeysPath, $"update-passkey-{ownForm}", ("CredentialId", credentialId), ("Action", "delete"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response;
    }

    private static async Task<(string UserId, HttpClient Client)> SignInAsync(RealCookieAccountFixture fixture)
    {
        var account = await fixture.CreateUserAsync();
        var client = fixture.CreateClient();
        using var login = await RealCookieAccountFixture.LoginAsync(client, account.Email, account.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (account.Id, client);
    }

    private static async Task<string> AddPasskeyAsync(RealCookieAccountFixture fixture, string userId, string name)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId);
        var passkey = new UserPasskeyInfo(
            RandomNumberGenerator.GetBytes(16), publicKey: [1], fixture.Clock.GetUtcNow(), signCount: 0, transports: null,
            isUserVerified: true, isBackupEligible: false, isBackedUp: false, attestationObject: [1], clientDataJson: [1])
        {
            Name = name
        };
        Assert.True((await users.AddOrUpdatePasskeyAsync(user!, passkey)).Succeeded);
        return Base64Url.EncodeToString(passkey.CredentialId);
    }

    private static async Task<string[]> ReadPasskeysAsync(RealCookieAccountFixture fixture, string userId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var passkeys = await users.GetPasskeysAsync((await users.FindByIdAsync(userId))!);
        return [.. passkeys.OrderBy(passkey => passkey.Name, StringComparer.Ordinal).Select(passkey => Base64Url.EncodeToString(passkey.CredentialId))];
    }
}
