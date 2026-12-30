using System.IO.Pipelines;
using System.Text.Json;
using Sailfold.Core.Auditing;
using Sailfold.Data;
using Sailfold.Lens.SmartHome.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog;

namespace Sailfold.Gateway;

/// <summary>Local chat status and questions for the web and mobile apps.</summary>
internal static class LocalChatEndpoint
{
    /// <summary>The rate limit of both routes.</summary>
    internal const string Limit = "web-chat";
    private const string MobilePath = "/mobile/chat";

    private const int MaxBodyBytes = 16 * 1024;

    /// <summary>Why chat is off, or what runs it.</summary>
    /// <param name="Options">The settings, when chat is on.</param>
    /// <param name="Problem">What is wrong with the settings, when they were set and refused.</param>
    internal sealed record State(LocalChatOptions? Options, string? Problem);

    /// <summary>Reads the settings and registers the model client when they are usable. Chat stays off otherwise.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The Gateway configuration.</param>
    internal static State AddLocalChat(this IServiceCollection services, IConfiguration configuration)
    {
        State state;
        try
        {
            state = new State(LocalChatOptions.Load(configuration), null);
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning("Local chat is unavailable. {SettingProblem}", ex.Message);
            state = new State(null, ex.Message);
        }
        services.AddSingleton(state);
        if (state.Options is not { } options)
            return state;
        services
            .AddHttpClient(LocalChatModel.HttpClientName, client =>
            {
                // The question's own deadline ends a slow request.
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.MaxResponseContentBufferSize = LocalChatModel.MaxResponseBytes;
            })
            // No redirect and no proxy, so records cannot leave this computer.
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false }
            )
            .RemoveAllLoggers();
        services.AddTransient(sp => new LocalChatModel(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(LocalChatModel.HttpClientName),
                options
        ));
        services.AddTransient(sp => new LocalChat(
            sp.GetRequiredService<LocalChatModel>(),
            options,
            sp.GetRequiredService<GatewayOptions>(),
            sp.GetRequiredService<TimeProvider>()
        ));
        services.AddSingleton(options);
        return state;
    }

    /// <summary>Maps the chat routes for signed-in browsers and verified phone sessions.</summary>
    /// <param name="app">The route builder.</param>
    internal static void MapLocalChat(this IEndpointRouteBuilder app)
    {
        app.MapApi(HttpMethods.Get, "/web/chat", (HttpContext http, State state) =>
                Refusal(http) ?? Results.Json(new ChatStatus(state.Options is not null, state.Problem)))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .Produces<ChatStatus>()
            .Documented(
                "getChatStatus",
                "Chat",
                "Whether local chat is on",
                "Says whether questions are answered, and what is wrong with the settings when they were refused.",
                new(ApiAuth.Web, [])
            );
        app.MapApi(HttpMethods.Post, "/web/chat", (HttpContext http, State state) => AskAsync(http, state))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .Produces<LocalChatAnswer>()
            .Documented(
                "askChat",
                "Chat",
                "Ask the local model a question",
                "Answers one question from the member's records. A request to pause reminders may return a short-lived proposal for the member to review. No conversation is saved.",
                new(ApiAuth.Web, [400, 409, 502, 503], typeof(ChatQuestion))
            );
        app.MapApi(HttpMethods.Get, MobilePath, (HttpContext http, State state) =>
                Refusal(http, mobile: true) ?? Results.Json(new ChatStatus(state.Options is not null, state.Problem)))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .Produces<ChatStatus>()
            .Documented("getMobileChatStatus", "Chat", "Whether phone chat is on",
                "Reports whether this Gateway is configured to answer with the local model.", new(ApiAuth.Phone, [400]));
        app.MapApi(HttpMethods.Post, MobilePath, (HttpContext http, State state) => AskAsync(http, state, mobile: true))
            .RequireAuthorization(GatewayPolicy.KnownUser)
            .RequireRateLimiting(Limit)
            .Produces<LocalChatAnswer>()
            .Documented("askMobileChat", "Chat", "Ask the local model from the phone",
                "Answers one question using the signed-in member's lookups. A request to pause reminders may return a pending proposal for the member's review.",
                new(ApiAuth.Phone, [400, 409, 502, 503], typeof(ChatQuestion)));
    }

    /// <summary>Whether the request is for a phone chat route, including its versioned address.</summary>
    internal static bool IsMobilePath(HttpContext http) =>
        ApiRoutes.Unversioned(http.Request.Path).StartsWithSegments(MobilePath);

    /// <summary>Refuses a chat request without the applicable app session or read access.</summary>
    internal static IResult? Refusal(HttpContext http, bool mobile = false)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (mobile && !http.Request.IsHttps)
            return ApiProblem.Result(400, "Phone chat requires HTTPS. Check your Gateway address and reconnect.");
        if (mobile && http.Features.Get<MobileSession>() is null)
            return MobileSessionRequired();
        if (!mobile && http.User.Identity?.AuthenticationType != WebSignIn.SessionScheme)
            return ApiProblem.Result(401, "Chat accepts only the web app's sign-in. Sign in on the Sailfold website.");
        return GatewayPolicy.AccessOf(http.User) is "read" or "write"
            ? null
            : ApiProblem.Result(403, "This account cannot use chat. Ask the household administrator to check its access.");
    }

    /// <summary>Explains how to renew a missing or revoked mobile session.</summary>
    internal static IResult MobileSessionRequired() =>
        ApiProblem.Result(401, "Phone chat requires a current mobile session. Sign in on the phone again and retry.");

    private static async Task<IResult> AskAsync(HttpContext http, State state, bool mobile = false)
    {
        if (Refusal(http, mobile) is { } refused)
            return refused;
        if (state.Options is null)
            return ApiProblem.Result(
                503,
                state.Problem
                    ?? $"Chat is not set up. The household administrator sets {LocalChatOptions.Section}:Endpoint and :Model. The guided questions still work."
            );
        if (MemberSession.From(http) is not { } session)
            return ApiProblem.Result(
                409,
                "Your sign-in is not linked to a household person. Ask the household administrator to link it with scripts/add-household-member.ps1, then sign in again."
            );

        var question = await QuestionAsync(http);
        if (question is null || question.Length == 0 || question.Length > LocalChat.MaxQuestionChars)
            return ApiProblem.Result(400, $"Type a question of 1 to {LocalChat.MaxQuestionChars} characters.");

        var ct = http.RequestAborted;
        var chat = http.RequestServices.GetRequiredService<LocalChat>();
        try
        {
            var member = await MemberAsync(http, session, ct);
            var answer = await AnswerAsync(http, chat, question, member, ct);
            // Neither the question nor the answer is logged; each tool call has its own audit line.
            Log.Information("Local chat answered {Caller} with {Lookups} lookups", GatewayToolFilters.Caller(http), answer.Sources.Count);
            return Results.Json(answer);
        }
        catch (LocalChatException ex)
        {
            Log.Warning(ex, "Local chat could not answer {Caller}", GatewayToolFilters.Caller(http));
            return ApiProblem.Result(502, ex.Message);
        }
    }

    private static async Task<string?> QuestionAsync(HttpContext http)
    {
        if (!http.Request.HasJsonContentType() || http.Request.ContentLength is null or > MaxBodyBytes)
            return null;
        try
        {
            var body = await http.Request.ReadFromJsonAsync<JsonElement>(http.RequestAborted);
            return body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("question", out var question)
                && question.ValueKind == JsonValueKind.String
                ? question.GetString()!.Trim()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Both facts come from the signed-in session, never from the request body.
    private static async Task<ChatToolSelector.Member> MemberAsync(HttpContext http, MemberSession session, CancellationToken ct)
    {
        using var audit = AuditContext.Begin(GatewayToolFilters.Caller(http), "remote", http.TraceIdentifier);
        await using var db = await http
            .RequestServices.GetRequiredService<IDbContextFactory<CoreDbContext>>()
            .CreateDbContextAsync(ct);
        var caller = await HouseholdAccess.ResolveCallerAsync(db);
        return new ChatToolSelector.Member(
            await HouseholdAccess.IsAdultAsync(db, session.PersonId, ct),
            http.RequestServices.GetService<SmartHomeAccess>()?.IsOwner(caller) == true
        );
    }

    /// <summary>
    /// Answers through an MCP server that lives only for this request, so every lookup passes the same filters as
    /// <c>/mcp</c> with the member's own request.
    /// </summary>
    /// <param name="http">The member's request.</param>
    /// <param name="chat">The chat.</param>
    /// <param name="question">The checked question.</param>
    /// <param name="member">What the Lenses require of this member.</param>
    /// <param name="ct">Cancellation of the request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<LocalChatAnswer> AnswerAsync(
        HttpContext http,
        LocalChat chat,
        string question,
        ChatToolSelector.Member member,
        CancellationToken ct
    )
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        var loggers = http.RequestServices.GetRequiredService<ILoggerFactory>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            http.RequestServices.GetRequiredService<IOptions<McpServerOptions>>().Value,
            loggers,
            http.RequestServices
        );
        var serving = server.RunAsync(stop.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(
                new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()),
                loggerFactory: loggers,
                cancellationToken: ct
            );
            return await chat.AskAsync(question, client, http, member, ct);
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await serving;
            }
            catch (OperationCanceledException)
            {
                // Expected: this request's server is being closed.
            }
        }
    }
}
