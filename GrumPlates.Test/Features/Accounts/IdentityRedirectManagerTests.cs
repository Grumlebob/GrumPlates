using GrumPlates.Features.Accounts.Blazor;
using Microsoft.AspNetCore.Components;

namespace GrumPlates.Test.Features.Accounts;

public sealed class IdentityRedirectManagerTests
{
    [Theory]
    [InlineData("//attacker.example/books")]
    [InlineData("/\\attacker.example/books")]
    [InlineData("https://attacker.example/books")]
    [InlineData("https://site.example.test.attacker.example/")]
    [InlineData("javascript:alert(1)")]
    [InlineData(null)]
    public void RedirectTo_NeverLeavesThisSite(string? returnUrl) =>
        Assert.StartsWith("https://site.example.test/", DestinationOf(returnUrl), StringComparison.Ordinal);

    [Theory]
    [InlineData("Account/Manage", "https://site.example.test/Account/Manage")]
    [InlineData("/items/7?tab=notes", "https://site.example.test/items/7?tab=notes")]
    [InlineData("https://site.example.test/items?next=//elsewhere.example", "https://site.example.test/items?next=//elsewhere.example")]
    public void RedirectTo_KeepsAddressesOnThisSite(string returnUrl, string expected) =>
        Assert.Equal(expected, DestinationOf(returnUrl));

    private static string DestinationOf(string? returnUrl)
    {
        var navigation = new RecordingNavigationManager();
        new IdentityRedirectManager(navigation).RedirectTo(returnUrl);
        return navigation.Destination!;
    }

    private sealed class RecordingNavigationManager : NavigationManager
    {
        public RecordingNavigationManager() => Initialize("https://site.example.test/", "https://site.example.test/Account/Login");

        public string? Destination { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options) => Destination = ToAbsoluteUri(uri).AbsoluteUri;
    }
}
