using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using ApplicationUser = GrumPlates.Features.Accounts.Identity.ApplicationUser;

namespace GrumPlates.Features.Accounts.Blazor;

internal sealed class IdentityRedirectManager(NavigationManager navigationManager)
{
    public const string StatusCookieName = "Identity.StatusMessage";

    private static readonly CookieBuilder StatusCookieBuilder = new()
    {
        SameSite = SameSiteMode.Strict,
        HttpOnly = true,
        IsEssential = true,
        MaxAge = TimeSpan.FromSeconds(5),
    };

    public void RedirectTo(string? uri)
    {
        // Return URLs come from the link that opened the page. "//host" is a relative URI too, but it opens
        // another site, so resolve the address first and use the front page when it is not on this site.
        var site = new Uri(navigationManager.BaseUri);
        var isOnThisSite = Uri.TryCreate(site, uri, out var target) && site.IsBaseOf(target);
        navigationManager.NavigateTo(isOnThisSite ? target!.AbsoluteUri : site.AbsoluteUri);
    }

    public void RedirectTo(string uri, Dictionary<string, object?> queryParameters)
    {
        var uriWithoutQuery = navigationManager.ToAbsoluteUri(uri).GetLeftPart(UriPartial.Path);
        var newUri = navigationManager.GetUriWithQueryParameters(uriWithoutQuery, queryParameters);
        RedirectTo(newUri);
    }

    public void RedirectToWithStatus(string uri, string message, HttpContext context)
    {
        context.Response.Cookies.Append(StatusCookieName, message, StatusCookieBuilder.Build(context));
        RedirectTo(uri);
    }

    private string CurrentPath => navigationManager.ToAbsoluteUri(navigationManager.Uri).GetLeftPart(UriPartial.Path);

    public void RedirectToCurrentPage() => RedirectTo(CurrentPath);

    public void RedirectToCurrentPageWithStatus(string message, HttpContext context)
        => RedirectToWithStatus(CurrentPath, message, context);

    public void RedirectToInvalidUser(UserManager<ApplicationUser> userManager, HttpContext context)
        => RedirectToWithStatus("Account/InvalidUser", "Error: Unable to load the current user.", context);
}
