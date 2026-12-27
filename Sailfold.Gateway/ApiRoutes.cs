namespace Sailfold.Gateway;

/// <summary>
/// The versioned addresses of the JSON API (docs/standards/http-api-guidelines.md). Each route is also served at its older,
/// unversioned address for app builds already installed. Remove an older address only once no supported build calls it.
/// </summary>
internal static class ApiRoutes
{
    /// <summary>The path every versioned route starts with.</summary>
    internal const string Prefix = "/api/v1";

    /// <summary>The prefixes a route group is mapped under: the older address and the versioned one.</summary>
    internal static readonly string[] Prefixes = ["", Prefix];

    /// <summary>
    /// The path without the version prefix, so that a rule written for a route covers both of its addresses. Every check on
    /// a request path (sign-in scheme, listener, error format) goes through this.
    /// </summary>
    /// <param name="path">A request path.</param>
    /// <returns>The path after <see cref="Prefix">Prefix</see>, or the path itself when it does not start with it.</returns>
    internal static PathString Unversioned(PathString path) =>
        path.StartsWithSegments(Prefix, out var rest) ? rest : path;

    /// <summary>
    /// Maps a JSON route at its versioned and its older address with one handler. What is added to the returned builder
    /// (authorization, limits, metadata) applies to both.
    /// </summary>
    /// <param name="app">The route builder.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="pattern">The route without the version prefix.</param>
    /// <param name="handler">The handler.</param>
    /// <returns>A builder over both routes.</returns>
    internal static RouteHandlerBuilder MapApi(
        this IEndpointRouteBuilder app,
        string method,
        string pattern,
        Delegate handler
    ) => new([app.MapMethods(pattern, [method], handler), app.MapMethods(Prefix + pattern, [method], handler)]);
}
