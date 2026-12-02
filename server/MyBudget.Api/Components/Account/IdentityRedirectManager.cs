using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using MyBudget.Data;

namespace MyBudget.Components.Account
{
    internal sealed class IdentityRedirectManager(NavigationManager navigationManager)
    {
        public const string StatusCookieName = "Identity.StatusMessage";

        /// <summary>Where a successful sign-in lands when no (local) ReturnUrl was given: the SPA.</summary>
        public const string DefaultLandingPath = "/money/";

        private static readonly CookieBuilder StatusCookieBuilder = new()
        {
            SameSite = SameSiteMode.Strict,
            HttpOnly = true,
            IsEssential = true,
            MaxAge = TimeSpan.FromSeconds(5),
        };

        public void RedirectTo(string? uri)
        {
            uri ??= "";

            // Prevent open redirects.
            if (!Uri.IsWellFormedUriString(uri, UriKind.Relative))
            {
                uri = navigationManager.ToBaseRelativePath(uri);
            }

            navigationManager.NavigateTo(uri);
        }

        /// <summary>Honours a ReturnUrl only when it is a local path; anything else lands on the default.</summary>
        public void RedirectToReturnUrlOrDefault(string? returnUrl)
            => RedirectTo(IsLocalUrl(returnUrl) ? returnUrl! : DefaultLandingPath);

        /// <summary>
        /// OS-independent local-URL rule (same as ASP.NET's <c>Url.IsLocalUrl</c>): a single leading slash
        /// not followed by another slash or a backslash, or a <c>~/</c> app-relative path. Rejects absolute
        /// URLs and the protocol-relative forms browsers treat as off-site.
        /// </summary>
        internal static bool IsLocalUrl(string? url)
        {
            if (string.IsNullOrEmpty(url))
                return false;
            if (url[0] == '/')
                return url.Length == 1 || (url[1] != '/' && url[1] != Backslash && !HasControlChar(url));
            if (url[0] == '~' && url.Length > 1 && url[1] == '/')
                return url.Length == 2 || (url[2] != '/' && url[2] != Backslash && !HasControlChar(url));
            return false;
        }

        private const char Backslash = (char)92;

        private static bool HasControlChar(string url) => url.Any(char.IsControl);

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

        public void RedirectToInvalidUser(UserManager<AppUser> userManager, HttpContext context)
            => RedirectToWithStatus("Account/InvalidUser", $"Error: Unable to load user with ID '{userManager.GetUserId(context.User)}'.", context);
    }
}
