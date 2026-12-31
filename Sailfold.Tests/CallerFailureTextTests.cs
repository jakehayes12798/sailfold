using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Sailfold.Gateway;
using Sailfold.Lens.Health.Services;
using Sailfold.Lens.Pets.Services;
using Sailfold.Core.Tools;
using Microsoft.AspNetCore.Http;

namespace Sailfold.Tests;

/// <summary>Failure text that is saved or returned must not carry a library's message, and must say where the detail is.</summary>
public class CallerFailureTextTests
{
    private const string Base = "https://fhir.example.org/api/FHIR/R4";

    private sealed class Failing(Func<Exception> failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(failure());
    }

    private sealed class RefusedSearch : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("""{"issue":[{"diagnostics":"synthetic-upstream-detail"}]}"""),
            });
    }

    private static List<JsonElement> DocumentReference() =>
        [
            JsonDocument
                .Parse("""{"resourceType":"DocumentReference","id":"d","content":[{"attachment":{"contentType":"application/xml","url":"Binary/a"}}]}""")
                .RootElement.Clone(),
        ];

    /// <summary>A search the network failed is noted by its kind with a log reference, not the runtime's message.</summary>
    [Fact]
    public async Task A_failed_search_note_names_a_log_reference()
    {
        var fetched = await SmartFhirSync.FetchAsync(
            new HttpClient(new Failing(() => new HttpRequestException(HttpRequestError.NameResolutionError, "synthetic-runtime-text"))),
            Base,
            "synthetic-token",
            "pat1",
            CancellationToken.None,
            new HashSet<string> { "patient/Condition.read" }
        );

        Assert.NotEmpty(fetched.Notes);
        Assert.All(fetched.Notes, note =>
        {
            Assert.Contains("NameResolutionError", note);
            Assert.Contains("under reference", note);
            Assert.DoesNotContain("synthetic-runtime-text", note);
        });
    }

    /// <summary>A search refusal retains its HTTP status and a reference without saving the upstream diagnostic.</summary>
    [Fact]
    public async Task A_refused_search_does_not_store_the_upstream_diagnostic()
    {
        using var http = new HttpClient(new RefusedSearch());
        var fetched = await SmartFhirSync.FetchAsync(
            http, Base, "synthetic-token", "pat1", CancellationToken.None,
            new HashSet<string> { "patient/Condition.read" }
        );

        Assert.Equal(2, fetched.Notes.Count);
        Assert.All(fetched.Notes, note =>
        {
            Assert.Contains("HTTP 403", note);
            Assert.Contains("under reference", note);
            Assert.DoesNotContain("synthetic-upstream-detail", note);
        });
    }

    /// <summary>A document download that fails while connecting or reading is noted the same way.</summary>
    /// <param name="whileReading">Whether the failure is an <see cref="IOException">IOException</see>.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_document_note_names_a_log_reference(bool whileReading)
    {
        var notes = new List<string>();
        await SmartFhirSync.DownloadDocumentsAsync(
            new HttpClient(new Failing(() => whileReading
                ? new IOException("synthetic-runtime-text")
                : new HttpRequestException(HttpRequestError.ConnectionError, "synthetic-runtime-text"))),
            Base,
            new Uri(Base),
            "synthetic-token",
            DocumentReference(),
            notes,
            CancellationToken.None
        );

        var note = Assert.Single(notes);
        Assert.DoesNotContain("Binary/a", note);
        Assert.Contains("under reference", note);
        Assert.DoesNotContain("synthetic-runtime-text", note);
    }

    /// <summary>A damaged PDF is described without the reader library's message.</summary>
    [Fact]
    public void A_damaged_pdf_is_refused_without_the_library_message()
    {
        var error = Assert.Throws<ToolException>(() =>
            PetPdfReader.Read(Encoding.ASCII.GetBytes("%PDF-1.4\nnot a real document"), "synthetic.pdf")
        );

        Assert.Matches(@"^The PDF reader could not read 'synthetic\.pdf' \([^:]+\)\. The full detail is in the server log under reference [0-9a-f]{8}\. Open it", error.Message);
    }

    /// <summary>A next step given by the caller replaces the general one, so the text never gives two.</summary>
    [Fact]
    public void A_given_next_step_is_the_only_one()
    {
        var text = ToolErrors.CallerText("Recording", new InvalidOperationException("synthetic-runtime-text"), "Approve it again.");

        Assert.Contains("Next step: Approve it again.", text);
        Assert.DoesNotContain("try again", text);
        Assert.DoesNotContain("synthetic-runtime-text", text);
        Assert.Equal("Refused. Approve it again.", ToolErrors.CallerText("Recording", new ToolException("Refused."), "Approve it again."));
    }

    /// <summary>A webhook setup call lets an access error the runtime threw through as a server fault, not a 403 quoting it.</summary>
    [Fact]
    public async Task Webhook_setup_does_not_return_a_runtime_access_message()
    {
        var http = new DefaultHttpContext();
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(GatewayPolicy.AccessClaim, "write")], "test"));
        http.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            InboundWebhookEndpoints.SignedInAsync(http, true, () =>
                Task.FromResult<IResult>(Results.Ok(File.ReadAllBytes(Path.TrimEndingDirectorySeparator(Path.GetTempPath())))))
        );
    }

    /// <summary>An upload refusal written by the runtime is a server fault, not a 403 carrying its message.</summary>
    [Fact]
    public async Task An_upload_does_not_return_a_runtime_access_message()
    {
        var http = new DefaultHttpContext();
        http.Request.IsHttps = true;
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream("{}"u8.ToArray());
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(GatewayPolicy.AccessClaim, "write")], "test"));
        http.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            PhoneUpload.ImportAsync<Dictionary<string, string>>(
                http,
                "Synthetic",
                1024,
                (_, _, _) => Task.FromResult<object>(File.ReadAllBytes(Path.TrimEndingDirectorySeparator(Path.GetTempPath())))
            )
        );
    }
}
