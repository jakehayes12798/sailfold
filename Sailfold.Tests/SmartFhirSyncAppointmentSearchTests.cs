using System.Net;
using System.Text;
using Sailfold.Lens.Health.Services;

namespace Sailfold.Tests;

/// <summary>Regression coverage for the date bound that the Appointment search must carry (issue #170).</summary>
public sealed class SmartFhirSyncAppointmentSearchTests
{
    private const string Base = "https://fhir.example.org/r4";

    /// <summary>Answers like Oracle Health: an Appointment search for a patient is refused without a date parameter.</summary>
    private sealed class DateRequiringServer : HttpMessageHandler
    {
        public List<string> AppointmentQueries { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri!;
            var body = "{\"resourceType\":\"Bundle\",\"entry\":[]}";
            if (uri.AbsolutePath.EndsWith("/Appointment", StringComparison.Ordinal))
            {
                var query = Uri.UnescapeDataString(uri.Query);
                AppointmentQueries.Add(query);
                if (!query.Contains("&date=", StringComparison.Ordinal))
                    return Task.FromResult(
                        Respond(
                            HttpStatusCode.BadRequest,
                            "{\"resourceType\":\"OperationOutcome\",\"issue\":[{\"diagnostics\":"
                                + "\"at least one of date and -date-or-req-period must be provided\"}]}"
                        )
                    );
                body =
                    "{\"resourceType\":\"Bundle\",\"entry\":[{\"resource\":{\"resourceType\":\"Appointment\","
                    + "\"id\":\"synthetic-appointment\",\"status\":\"booked\"}}]}";
            }
            return Task.FromResult(Respond(HttpStatusCode.OK, body));
        }

        private static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
            new(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/fhir+json"),
            };
    }

    /// <summary>The search carries an open-ended lower date bound, so past and future appointments both come back.</summary>
    [Fact]
    public async Task Appointments_are_fetched_from_a_server_that_requires_a_date()
    {
        var server = new DateRequiringServer();
        using var http = new HttpClient(server);

        var fetched = await SmartFhirSync.FetchAsync(
            http,
            Base,
            "synthetic-access-token",
            "synthetic-patient",
            default
        );

        Assert.Equal(0, fetched.SearchesFailed);
        Assert.Contains(fetched.Resources, r =>
            r.GetProperty("resourceType").GetString() == "Appointment"
        );
        Assert.Equal(
            "?patient=synthetic-patient&date=ge1900-01-01T00:00:00Z",
            Assert.Single(server.AppointmentQueries)
        );
    }
}
