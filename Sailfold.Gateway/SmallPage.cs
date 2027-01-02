namespace Sailfold.Gateway;

/// <summary>The plain HTML page of a one-use link, such as the smart home connection and confirmation pages.</summary>
internal static class SmallPage
{
    /// <summary>Keeps the reply out of caches and its address out of the next request.</summary>
    /// <param name="context">The request.</param>
    internal static void NoStoreAndNoReferrer(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    /// <summary>The start of a plain page: doctype, character set, phone-width viewport and title.</summary>
    /// <param name="title">The title. The caller encodes any value in it.</param>
    /// <param name="root">An opening <c>html</c> tag to put after the doctype, when the page needs one.</param>
    /// <returns>The markup that comes before the body.</returns>
    internal static string Head(string title = "Sailfold", string root = "") =>
        $"<!doctype html>{root}<meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>{title}</title>";

    /// <summary>Wraps an HTML fragment in the page shell.</summary>
    /// <param name="body">The fragment. The caller encodes any value in it.</param>
    /// <param name="status">The HTTP status.</param>
    /// <returns>The page.</returns>
    internal static IResult Html(string body, int status) =>
        Results.Content(
            $"{Head()}<body style=\"font-family:sans-serif;margin:2rem;max-width:36rem\">{body}",
            "text/html; charset=utf-8",
            statusCode: status
        );
}
