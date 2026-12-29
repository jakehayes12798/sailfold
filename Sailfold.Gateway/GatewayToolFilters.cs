using System.Security.Claims;
using Sailfold.Core.Auditing;
using Sailfold.Core.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>
/// The checks every tool request passes: only tools the caller may use are listed, a call is refused unless it is allowed,
/// it runs under the caller's own audit identity, and it is logged. <c>/mcp</c> and the web chat share them.
/// </summary>
internal static class GatewayToolFilters
{
    // Tools whose links are finished only in the requester's web session.
    private static readonly HashSet<string> RequesterLinkTools = new(StringComparer.Ordinal)
    {
        "start_plaid_link",
        "start_credit_report_import",
        "start_health_connection",
        "start_mailbox_connection",
    };

    /// <summary>Adds the permission, audit and argument checks to an MCP server.</summary>
    /// <param name="f">The server's request filters.</param>
    /// <param name="options">The Gateway settings.</param>
    /// <param name="webSignIn">Whether web sign-in works. Without it, tools whose links need a web session are refused.</param>
    internal static void Add(IMcpRequestFilterBuilder f, GatewayOptions options, bool webSignIn = true)
    {

        f.AddListToolsFilter(next =>
            async (ctx, ct) =>
            {
                var result = await next(ctx, ct);
                var http = ctx.Services!.GetRequiredService<IHttpContextAccessor>().HttpContext;
                result.Tools = result.Tools.Where(t => GatewayPolicy.MayCall(options, http, t.Name)).ToList();
                return result;
            }
        );
        f.AddCallToolFilter(next =>
            async (ctx, ct) =>
            {
                var http = ctx.Services!.GetRequiredService<IHttpContextAccessor>().HttpContext;
                var access = GatewayPolicy.AccessOf(http?.User);
                var tool = ctx.Params?.Name ?? "";
                var who = Caller(http);
                if (!GatewayPolicy.MayCall(options, http, tool))
                {
                    Log.Warning(
                        "DENIED tool {Tool} for {Subject} (access {Access})",
                        tool,
                        who,
                        access ?? "none"
                    );
                    return new CallToolResult
                    {
                        IsError = true,
                        Content =
                        [
                            new TextContentBlock
                            {
                                Text = GatewayPolicy.DeniedMessage(http?.User, tool),
                            },
                        ],
                    };
                }
                if (LinkRefusal(tool, webSignIn) is { } refusal)
                {
                    Log.Warning("Tool {Tool} refused because web sign-in is not set up, so its link could not be finished.", tool);
                    return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = refusal }] };
                }
                using var auditScope = AuditContext.Begin(
                    who,
                    "remote",
                    http?.TraceIdentifier ?? Guid.NewGuid().ToString("N"),
                    mayWrite: access == "write"
                );
                var outcome = await next(ctx, ct);
                // Audit: who called what and whether it worked. Arguments and results are deliberately not logged.
                Log.Information(
                    "AUDIT tool {Tool} by {Subject} error={IsError}",
                    tool,
                    who,
                    outcome.IsError == true
                );
                if (outcome.IsError == true && http is not null && options.IsMobile(http.User))
                {
                    var diagnostic = MobileToolError.Redact(
                        outcome.Content.OfType<TextContentBlock>().Select(block => block.Text)
                    );
                    Log.Warning(
                        "Mobile tool {Tool} rejected request {Reference} with category {Category}. Inspect the gateway audit request {RequestId}.",
                        tool,
                        diagnostic.Reference,
                        diagnostic.Category,
                        http.TraceIdentifier
                    );
                    return new CallToolResult
                    {
                        IsError = true,
                        Content =
                        [
                            new TextContentBlock { Text = diagnostic.Category },
                            new TextContentBlock
                            {
                                Text = "Sailfold reference " + diagnostic.Reference,
                            },
                        ],
                    };
                }
                return outcome;
            }
        );
        // Added last so it runs inside the audit filter above, which then records the rejection like any other tool error.
        f.AddCallToolFilter(ToolArgumentErrors.Filter);
    }

    /// <summary>Why a tool that makes a sign-in or import link is refused on a server without web sign-in.</summary>
    /// <param name="tool">The tool being called.</param>
    /// <param name="webSignIn">Whether web sign-in works.</param>
    /// <returns>The message for the caller, or <see langword="null"/> when the tool may run.</returns>
    internal static string? LinkRefusal(string tool, bool webSignIn) =>
        !webSignIn && RequesterLinkTools.Contains(tool)
            ? $"{tool} made no link, because this server has no web sign-in and the link could only be finished in the Sailfold web app. The household administrator sets Gateway:Web:ClientId and Gateway:Web:ClientSecretSecretId (docs/web-app.md), then restarts the gateway."
            : null;

    /// <summary>The caller's identity as audit records and access rules name it.</summary>
    /// <param name="http">The current request, or <see langword="null"/> outside a request.</param>
    /// <returns>The issuer and subject joined, or <c>unknown</c>.</returns>
    internal static string Caller(HttpContext? http)
    {
        var issuer = http?.User.FindFirstValue("iss");
        var subject = http?.User.FindFirstValue("sub");
        return !string.IsNullOrWhiteSpace(issuer) && !string.IsNullOrWhiteSpace(subject)
            ? $"{issuer}|{subject}"
            : "unknown";
    }
}
