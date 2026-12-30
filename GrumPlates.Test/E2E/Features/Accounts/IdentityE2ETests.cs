using GrumPlates.Test.E2E.Support;
using GrumPlates.Test.TestSupport.Integration;
using Microsoft.Playwright;

namespace GrumPlates.Test.E2E.Features.Accounts;

[Collection(TestCollectionNames.E2E)]
public sealed class IdentityE2ETests : BlazorE2ETestBase
{
    [Fact(Skip = "Set RUN_E2E=1 to run Playwright E2E tests.", SkipUnless = nameof(E2ETestGuard.IsEnabled), SkipType = typeof(E2ETestGuard))]
    [Trait("Category", "E2E")]
    public async Task Identity_CanLoginLogoutAndOpenProfile()
    {
        await RunWithFailureScreenshotAsync(async () =>
        {
            var email = await SignInAsSeededUserAsync();

            var accountLink = Page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = email });
            var visibleAccountLink = await MakeNavigationItemVisibleAsync(accountLink);
            await Expect(visibleAccountLink)
                .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });

            var logoutButton = Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Logout" });
            var visibleLogoutButton = await MakeNavigationItemVisibleAsync(logoutButton);
            await visibleLogoutButton.ClickAsync();
            var loginLink = Page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Login" });
            var visibleLoginLink = await MakeNavigationItemVisibleAsync(loginLink);
            await Expect(visibleLoginLink)
                .ToBeVisibleAsync();

            await SignInAsSeededUserAsync();
            visibleAccountLink = await MakeNavigationItemVisibleAsync(accountLink);
            await Expect(visibleAccountLink)
                .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });

            await visibleAccountLink.ClickAsync();
            await Expect(Page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Profile" }))
                .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });

            await GoToAsync("/Account/Manage/Passkeys");
            await Expect(Page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Manage your passkeys" }))
                .ToBeVisibleAsync();
            await Expect(Page.GetByText("No passkeys are registered.")).ToBeVisibleAsync();
            await Expect(Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add a new passkey" }))
                .ToBeVisibleAsync();
            await Page.WaitForFunctionAsync("() => customElements.get('passkey-submit') !== undefined");

            visibleLogoutButton = await MakeNavigationItemVisibleAsync(logoutButton);
            await visibleLogoutButton.ClickAsync();
            visibleLoginLink = await MakeNavigationItemVisibleAsync(loginLink);
            await Expect(visibleLoginLink)
                .ToBeVisibleAsync();

            // Local development has no SMTP, so recovery reports that it is unavailable.
            await GoToAsync("/Account/ForgotPassword");
            await Expect(Page.GetByText("This account operation is unavailable.")).ToBeVisibleAsync();
        });
    }

    [Fact(Skip = "Set RUN_E2E=1 to run Playwright E2E tests.", SkipUnless = nameof(E2ETestGuard.IsEnabled), SkipType = typeof(E2ETestGuard))]
    [Trait("Category", "E2E")]
    public async Task Passkey_CanBeAddedUsedToSignInAndDeleted()
    {
        await RunWithFailureScreenshotAsync(async () =>
        {
            var browser = await Context.NewCDPSessionAsync(Page);
            await browser.SendAsync("WebAuthn.enable");
            await browser.SendAsync("WebAuthn.addVirtualAuthenticator", new Dictionary<string, object>
            {
                ["options"] = new { protocol = "ctap2", transport = "internal", hasResidentKey = true, hasUserVerification = true, isUserVerified = true }
            });
            // The login page also offers passkeys while the user types. Turn that off, so that only the button can sign in.
            await Page.AddInitScriptAsync("PublicKeyCredential.isConditionalMediationAvailable = async () => false");
            var name = $"E2E passkey {Guid.NewGuid():N}";
            var passkey = Page.GetByRole(AriaRole.Row).Filter(new LocatorFilterOptions { HasText = name });

            var email = await SignInAsSeededUserAsync();
            await GoToAsync("/Account/Manage/Passkeys");
            await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add a new passkey" }).ClickAsync();
            await Page.GetByLabel("Passkey name").FillAsync(name);
            await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Continue" }).ClickAsync();
            await Expect(passkey).ToBeVisibleAsync();

            var logout = await MakeNavigationItemVisibleAsync(Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Logout" }));
            await logout.ClickAsync();
            await MakeNavigationItemVisibleAsync(Page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Login" }));

            await GoToAsync("/Account/Login");
            await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Log in with a passkey" }).ClickAsync();
            await MakeNavigationItemVisibleAsync(Page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = email }));

            await GoToAsync("/Account/Manage/Passkeys");
            await passkey.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Delete" }).ClickAsync();
            await Expect(Page.GetByText("Passkey deleted successfully.")).ToBeVisibleAsync();
            await Expect(passkey).ToHaveCountAsync(0);
        });
    }

    private async Task<ILocator> MakeNavigationItemVisibleAsync(ILocator locator)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var visible = await FirstVisibleAsync(locator);
            if (visible is not null)
            {
                return visible;
            }

            try
            {
                await OpenMobileNavigationMenuAsync();
                await WaitForNextAnimationFrameAsync();
            }
            catch (PlaywrightException exception) when (exception.Message.Contains("because of a navigation", StringComparison.Ordinal))
            {
                // Login and logout load a new page; look for the item there.
            }
        }

        await Expect(locator.First).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 5_000 });
        return locator.First;
    }

    private static async Task<ILocator?> FirstVisibleAsync(ILocator locator)
    {
        var count = await locator.CountAsync();
        for (var i = 0; i < count; i++)
        {
            var candidate = locator.Nth(i);
            if (await candidate.IsVisibleAsync())
            {
                return candidate;
            }
        }

        return null;
    }

    private async Task OpenMobileNavigationMenuAsync()
    {
        var mobileMenu = Page.GetByTestId("nav-menu");
        if (await mobileMenu.CountAsync() > 0)
        {
            await mobileMenu.EvaluateAsync("element => element.setAttribute('open', '')");
        }
    }

    private Task WaitForNextAnimationFrameAsync() =>
        Page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(resolve))");
}
