using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Sailfold.Tests;

/// <summary>The OpenAPI document covers the JSON API only, is deterministic, and is not exposed in production by default.</summary>
public sealed class ApiDocsTests
{
    /// <summary>
    /// The export command needs no settings, writes the same bytes each time, and describes the JSON API and nothing else.
    /// </summary>
    [Fact]
    public async Task The_exported_document_is_deterministic_and_holds_only_the_json_api()
    {
        var folder = Directory.CreateTempSubdirectory("guardianeye-openapi-test-");
        try
        {
            var first = await ExportAsync(Path.Combine(folder.FullName, "first.json"));
            var second = await ExportAsync(Path.Combine(folder.FullName, "second.json"));

            Assert.Equal(first, second);
            using var document = JsonDocument.Parse(first);
            var paths = document.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
            Assert.All(paths, p => Assert.True(ApiProblem.IsJsonApi(p), p));
            Assert.Contains("/attachments", paths);
            Assert.Contains("/mobile/recordings/preview", paths);
            Assert.Contains("/web/session", paths);
            Assert.Contains("/pet-care/read", paths);
            // Every route has a versioned address. The older one says so, but is not deprecated: the breaking-change check
            // would then let it be removed.
            var all = document.RootElement.GetProperty("paths");
            var older = paths.Where(p => !p.StartsWith(ApiRoutes.Prefix, StringComparison.Ordinal)).ToList();
            // A route added since versioning has no older address (docs/standards/http-api-guidelines.md).
            Assert.Equal(
                ["/api/v1/webhooks/inbound"],
                paths.Where(p => p.StartsWith(ApiRoutes.Prefix, StringComparison.Ordinal) && !older.Contains(p[ApiRoutes.Prefix.Length..]))
            );
            foreach (var path in older)
                foreach (var operation in all.GetProperty(path).EnumerateObject())
                {
                    var versioned = all.GetProperty(ApiRoutes.Prefix + path).GetProperty(operation.Name);
                    Assert.False(operation.Value.TryGetProperty("deprecated", out _), path);
                    Assert.Contains("older address", operation.Value.GetProperty("description").GetString());
                    Assert.DoesNotContain("older address", versioned.GetProperty("description").GetString());
                    Assert.Equal(
                        operation.Value.GetProperty("operationId").GetString() + "V1",
                        versioned.GetProperty("operationId").GetString()
                    );
                    Assert.Equal(
                        operation.Value.GetProperty("security").GetRawText(),
                        versioned.GetProperty("security").GetRawText()
                    );
                }
            Assert.DoesNotContain(
                paths,
                p => p.StartsWith("/web/admin", StringComparison.Ordinal)
                    || p.EndsWith("/view", StringComparison.Ordinal)
                    || p.EndsWith("/watch", StringComparison.Ordinal)
            );
            var upload = document.RootElement.GetProperty("paths").GetProperty("/health/connect/import").GetProperty("post");
            Assert.True(upload.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
            Assert.True(upload.GetProperty("responses").GetProperty("401").GetProperty("content").TryGetProperty(ApiProblem.ContentType, out _));

            // What the validators refuse a request without is required, and only that is.
            var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
            string[] Required(JsonElement schema) =>
                schema.TryGetProperty("required", out var names)
                    ? names.EnumerateArray().Select(n => n.GetString()!).Order().ToArray()
                    : [];
            var health = schemas.GetProperty("HealthConnectBatch");
            Assert.Equal(["batchId", "collectorVersion", "items", "sourceSystem"], Required(health));
            Assert.Equal("array", health.GetProperty("properties").GetProperty("items").GetProperty("type").GetString());
            Assert.Equal(
                ["dataOrigin", "end", "kind", "sourceKey", "start"],
                Required(health.GetProperty("properties").GetProperty("items").GetProperty("items"))
            );
            Assert.Equal(
                ["collectedAt", "collectorVersion", "days", "deviceId", "sourceSystem", "timeZone", "usageAccess"],
                Required(schemas.GetProperty("UsageBatch"))
            );
            Assert.Equal(["kind", "recordId"], Required(schemas.GetProperty("AttachmentMetadata")));
            Assert.Equal(["enable", "endpoint", "keys"], Required(schemas.GetProperty("WebPushSubscription")));
            Assert.Empty(Required(schemas.GetProperty("RecordingMetadata")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Unset, the documentation is served only in Development; the setting overrides either way.</summary>
    [Theory]
    [InlineData(null, "Production", false)]
    [InlineData(null, "Staging", false)]
    [InlineData(null, "Development", true)]
    [InlineData("true", "Production", true)]
    [InlineData("false", "Development", false)]
    public async Task The_documentation_is_off_in_production_unless_turned_on(string? setting, string environment, bool served)
    {
        await using var app = await StartAsync(setting, environment);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        var document = await client.GetAsync("/openapi/v1.json");
        var page = await client.GetAsync("/scalar/");

        var expected = served ? HttpStatusCode.OK : HttpStatusCode.NotFound;
        Assert.Equal(expected, document.StatusCode);
        Assert.Equal(expected, page.StatusCode);
        if (!served)
            return;
        // The Gateway's Content-Security-Policy blocks a script without this request's nonce.
        var scripts = Regex.Matches(await page.Content.ReadAsStringAsync(), "<script[^>]*>");
        Assert.NotEmpty(scripts);
        Assert.All(scripts, s => Assert.Contains("nonce=\"synthetic-nonce\"", s.Value));
    }

    /// <summary>A value that is neither true nor false stops the start with the setting and the remedy named.</summary>
    [Fact]
    public async Task A_malformed_setting_is_refused()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync("yes", "Production"));

        Assert.Contains(ApiDocs.EnabledKey, error.Message);
        Assert.Contains("true or false", error.Message);
    }

    /// <summary>The export switch must name its file.</summary>
    [Fact]
    public void The_export_switch_without_a_file_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => OpenApiExport.TargetOf([OpenApiExport.Switch]));

        Assert.Contains("needs the file to write", error.Message);
        Assert.Null(OpenApiExport.TargetOf(["--migrate"]));
    }

    private static async Task<WebApplication> StartAsync(string? setting, string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [ApiDocs.EnabledKey] = setting });
        builder.Services.AddApiDocs();
        var app = builder.Build();
        app.Use((context, next) =>
        {
            context.Items[WebHosting.CspNonceKey] = "synthetic-nonce";
            return next(context);
        });
        app.MapApiDocs();
        await app.StartAsync();
        return app;
    }

    private static async Task<string> ExportAsync(string path)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "GuardianEye.Gateway.dll"), OpenApiExport.Switch, path },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Installed settings must not reach the export; either of these would make it open the secret store.
        start.Environment["GuardianEye__Documents__EncryptionKeySecretId"] = "synthetic-secret-id";
        start.Environment["Gateway__Web__ClientSecretSecretId"] = "synthetic-secret-id";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(timeout.Token);
        Assert.True(process.ExitCode == 0, $"{OpenApiExport.Switch} exited {process.ExitCode}: {await output} {await errors}");
        return await File.ReadAllTextAsync(path);
    }
}
