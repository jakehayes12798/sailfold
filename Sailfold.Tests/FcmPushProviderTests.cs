using System.Net;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2.Responses;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Sailfold.Tests;

/// <summary>Verifies FCM configuration and provider behavior using synthetic HTTP exchanges.</summary>
public sealed class FcmPushProviderTests
{
    private const string Project = "synthetic-push-project";
    private const string Prefix = "GuardianEye:MobilePush:Fcm:";
    private const string SyntheticAccessToken = "synthetic-oauth-value";
    private static readonly PushMessage Message = new(
        "fcm",
        "synthetic-device-token",
        "Synthetic private title",
        "Synthetic private detail",
        "/activity/pets/6a7e0fac-4000-4fff-b6f0-c8c412f600c0",
        "6a7e0fac40004fffb6f0c8c412f600c0"
    );

    /// <summary>Disabled configuration leaves the vault unread.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public void DisabledDoesNotReadSecret(string? enabled) =>
        Assert.Null(
            FcmPushProvider.Load(Settings(enabled), _ => throw new InvalidOperationException())
        );

    /// <summary>Invalid opt-in settings identify the next step without reading from the vault.</summary>
    [Theory]
    [InlineData("maybe", Project, "c3ee658c-7d60-4301-b3c8-a503051ec410", "Enabled")]
    [InlineData("true", "wrong/project", "c3ee658c-7d60-4301-b3c8-a503051ec410", "ProjectId")]
    [InlineData("true", Project, "incorrect-reference", "ServiceAccountSecretId")]
    public void InvalidSettingsFailBeforeSecretRead(
        string enabled,
        string project,
        string secretId,
        string field
    )
    {
        var calls = 0;
        var problem = Assert.Throws<InvalidOperationException>(() =>
            FcmPushProvider.Load(Settings(enabled, project, secretId), _ =>
            {
                calls++;
                return null;
            })
        );
        Assert.Contains(Prefix + field, problem.Message);
        Assert.Equal(0, calls);
    }

    /// <summary>Rejects missing or unsuitable credentials without disclosing the stored content.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("synthetic-secret-content")]
    [InlineData("""{"type":"authorized_user","token_uri":"https://oauth2.googleapis.com/token"}""")]
    [InlineData("""{"type":"service_account","token_uri":"https://fixture.example/token"}""")]
    [InlineData(
        """{"type":"service_account","token_uri":"https://oauth2.googleapis.com/token","private_key":"synthetic-secret-content"}"""
    )]
    public void InvalidVaultCredentialReportsSafeNextStep(string? secret)
    {
        var problem = Assert.Throws<InvalidOperationException>(() =>
            FcmPushProvider.Load(Settings("true"), id =>
            {
                Assert.Equal("c3ee658c-7d60-4301-b3c8-a503051ec410", id);
                return secret;
            })
        );
        Assert.Contains("Check the Gateway Bitwarden machine account", problem.Message);
        Assert.DoesNotContain("synthetic-secret-content", problem.ToString());
        Assert.DoesNotContain("fixture.example", problem.ToString());
    }

    /// <summary>Checks the FCM protocol request and privacy-safe Android preview.</summary>
    [Fact]
    public async Task SendsGenericNotificationToFixedFirebaseEndpoint()
    {
        var calls = 0;
        using var handler = new SyntheticHandler(
            async (request, ct) =>
            {
                calls++;
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal(
                    $"https://fcm.googleapis.com/v1/projects/{Project}/messages:send",
                    request.RequestUri!.AbsoluteUri
                );
                Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
                Assert.Equal(SyntheticAccessToken, request.Headers.Authorization.Parameter);
                var json = await request.Content!.ReadAsStringAsync(ct);
                Assert.DoesNotContain(Message.Title, json);
                Assert.DoesNotContain(Message.Body, json);
                using var parsed = JsonDocument.Parse(json);
                var message = parsed.RootElement.GetProperty("message");
                Assert.Equal(Message.Token, message.GetProperty("token").GetString());
                Assert.Equal(
                    Message.DeepLink,
                    message.GetProperty("data").GetProperty("path").GetString()
                );
                Assert.Equal(
                    "Sailfold",
                    message.GetProperty("notification").GetProperty("title").GetString()
                );
                Assert.Equal(
                    "Open Sailfold to check Activity.",
                    message.GetProperty("notification").GetProperty("body").GetString()
                );
                var android = message.GetProperty("android");
                Assert.Equal("3600s", android.GetProperty("ttl").GetString());
                Assert.Equal(Message.CollapseKey, android.GetProperty("collapse_key").GetString());
                Assert.Equal(
                    "PRIVATE",
                    android.GetProperty("notification").GetProperty("visibility").GetString()
                );
                return Response(
                    HttpStatusCode.OK,
                    """{"name":"projects/synthetic-push-project/messages/abc"}"""
                );
            }
        );
        using var http = new HttpClient(handler);
        Assert.Equal(
            PushSendOutcome.Accepted,
            await Provider(http).SendAsync(Message, CancellationToken.None)
        );
        Assert.Equal(1, calls);
    }

    /// <summary>Only a typed FCM unregistration response invalidates the device token.</summary>
    [Theory]
    [InlineData(
        HttpStatusCode.NotFound,
        """{"error":{"details":[{"@type":"type.googleapis.com/google.firebase.fcm.v1.FcmError","errorCode":"UNREGISTERED"}]}}""",
        PushSendOutcome.TokenInvalid
    )]
    [InlineData(
        HttpStatusCode.NotFound,
        """{"error":{"message":"UNREGISTERED synthetic-device-token","details":[]}}""",
        PushSendOutcome.TransientFailure
    )]
    [InlineData(
        HttpStatusCode.NotFound,
        """{"error":{"details":[null,{"@type":"other","errorCode":"UNREGISTERED"}]}}""",
        PushSendOutcome.TransientFailure
    )]
    [InlineData(HttpStatusCode.NotFound, "malformed error body", PushSendOutcome.TransientFailure)]
    [InlineData(
        HttpStatusCode.BadRequest,
        """{"error":{"details":[{"@type":"type.googleapis.com/google.rpc.BadRequest","errorCode":"INVALID_ARGUMENT"}]}}""",
        PushSendOutcome.TransientFailure
    )]
    [InlineData(HttpStatusCode.Unauthorized, "", PushSendOutcome.TransientFailure)]
    [InlineData(HttpStatusCode.TooManyRequests, "", PushSendOutcome.TransientFailure)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", PushSendOutcome.TransientFailure)]
    public async Task ClassifiesResponseWithoutInvalidatingHealthyTokens(
        HttpStatusCode status,
        string body,
        PushSendOutcome expected
    )
    {
        using var handler = new SyntheticHandler((_, _) => Task.FromResult(Response(status, body)));
        using var http = new HttpClient(handler);
        Assert.Equal(expected, await Provider(http).SendAsync(Message, CancellationToken.None));
    }

    /// <summary>Unsupported providers and unavailable OAuth credentials do not send to FCM.</summary>
    [Fact]
    public async Task DoesNotSendForOtherProvidersOrCredentialFailure()
    {
        var requests = 0;
        var oauthCalls = 0;
        using var handler = new SyntheticHandler(
            (_, _) =>
            {
                requests++;
                return Task.FromResult(Response(HttpStatusCode.OK, "{}"));
            }
        );
        using var http = new HttpClient(handler);
        var provider = new FcmPushProvider(
            http,
            Project,
            _ =>
            {
                oauthCalls++;
                throw new HttpRequestException(SyntheticAccessToken);
            },
            NullLogger<FcmPushProvider>.Instance
        );

        Assert.Equal(
            PushSendOutcome.TransientFailure,
            await provider.SendAsync(Message with { Provider = "apns" }, CancellationToken.None)
        );
        Assert.Equal(0, oauthCalls);
        Assert.Equal(
            PushSendOutcome.TransientFailure,
            await provider.SendAsync(Message, CancellationToken.None)
        );
        Assert.Equal(1, oauthCalls);
        Assert.Equal(0, requests);
    }

    /// <summary>Failed pushes name the stage and a safe cause, never exception text or response messages.</summary>
    [Theory]
    [InlineData("oauth", "acquiring the Google access token", "invalid_grant")]
    [InlineData("network", "sending the request to FCM", "NameResolutionError")]
    [InlineData("unreadable", "reading the FCM error response", "Json")]
    [InlineData("refused", "PERMISSION_DENIED", "SENDER_ID_MISMATCH")]
    public async Task LogsStageAndSafeCause(string failure, string stage, string cause)
    {
        const string Private = "synthetic-private-detail";
        using var handler = new SyntheticHandler(
            (_, _) =>
                failure switch
                {
                    "network" => throw new HttpRequestException(
                        HttpRequestError.NameResolutionError,
                        Private
                    ),
                    "unreadable" => Task.FromResult(Response(HttpStatusCode.BadGateway, Private)),
                    _ => Task.FromResult(
                        Response(
                            HttpStatusCode.Forbidden,
                            """{"error":{"status":"PERMISSION_DENIED","message":"synthetic-private-detail","details":[{"@type":"type.googleapis.com/google.firebase.fcm.v1.FcmError","errorCode":"SENDER_ID_MISMATCH"}]}}"""
                        )
                    ),
                }
        );
        using var http = new HttpClient(handler);
        var logger = new RecordingLogger();
        var provider = new FcmPushProvider(
            http,
            Project,
            _ =>
                failure == "oauth"
                    ? throw new TokenResponseException(
                        new TokenErrorResponse
                        {
                            Error = "invalid_grant",
                            ErrorDescription = Private,
                        }
                    )
                    : Task.FromResult(SyntheticAccessToken),
            logger
        );

        Assert.Equal(
            PushSendOutcome.TransientFailure,
            await provider.SendAsync(Message, CancellationToken.None)
        );
        var line = Assert.Single(logger.Lines);
        Assert.Contains(stage, line);
        Assert.Contains(cause, line);
        Assert.DoesNotContain(Private, line);
        Assert.DoesNotContain(Message.Token, line);
    }

    private sealed class RecordingLogger : ILogger<FcmPushProvider>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            Assert.Null(exception);
            Lines.Add(formatter(state, exception));
        }
    }

    /// <summary>Caller cancellation is preserved for the dispatch loop.</summary>
    [Fact]
    public async Task PropagatesCallerCancellation()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        using var handler = new SyntheticHandler(
            (_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)
        );
        using var http = new HttpClient(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Provider(http).SendAsync(Message, canceled.Token)
        );
    }

    private static IConfiguration Settings(
        string? enabled,
        string project = Project,
        string secretId = "c3ee658c-7d60-4301-b3c8-a503051ec410"
    ) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [Prefix + "Enabled"] = enabled,
                    [Prefix + "ProjectId"] = project,
                    [Prefix + "ServiceAccountSecretId"] = secretId,
                }
            )
            .Build();

    private static FcmPushProvider Provider(HttpClient http) =>
        new(
            http,
            Project,
            _ => Task.FromResult(SyntheticAccessToken),
            NullLogger<FcmPushProvider>.Instance
        );

    private static HttpResponseMessage Response(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class SyntheticHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send
    ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => send(request, cancellationToken);
    }
}
