using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Sailfold.Data;
using Sailfold.Gateway;

namespace Sailfold.Tests;

/// <summary>Verifies Household Location over the Gateway's actual MCP transport.</summary>
/// <param name="fx">An isolated, migrated PostgreSQL database.</param>
public sealed class HouseholdLocationTransportTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>An authenticated streaming read has its cache header before the tool runs and returns the member's view.</summary>
    [DbFact]
    public async Task Streaming_location_reads_return_data_with_no_store()
    {
        const string subject = "synthetic-location-member";
        var login = DevTokens.Issuer + "|" + subject;
        var person = new DataSubject { Kind = DataSubjectKind.Person, DisplayName = "Synthetic Location Member" };
        await using (var db = fx.Core())
        {
            db.DataSubjects.Add(person);
            db.PersonAccounts.Add(new PersonAccount { PersonId = person.Id, Login = login });
            await db.SaveChangesAsync();
        }

        var options = new GatewayOptions
        {
            Audience = "urn:sailfold:location-transport-test",
            DevSigningKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
        };
        var folder = Path.Combine(Path.GetTempPath(), "sf-location-transport-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var address = $"http://127.0.0.1:{AdminExplorerGateTests.FreePort()}";
            using var client = GatewayRouteTests.Client(address);
            using var gateway = GatewayRouteTests.Launch(folder, new()
            {
                ["Gateway"] = new
                {
                    ListenUrl = address,
                    PublicUrl = address,
                    options.Audience,
                    options.DevSigningKey,
                    Users = new[] { new { Subject = login, Name = person.DisplayName, Access = "read" } },
                },
                ["Sailfold:Database:ConnectionString"] = fx.ConnectionString!,
                ["Sailfold:Documents:Root"] = Path.Combine(folder, "documents"),
                ["Sailfold:Logging:FilePath"] = Path.Combine(folder, "gateway.log"),
            }, "Development", out var log);

            try
            {
                await GatewayRouteTests.Ready(gateway, client, log);
                using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
                {
                    Content = JsonContent.Create(new
                    {
                        jsonrpc = "2.0",
                        id = 1,
                        method = "tools/call",
                        @params = new { name = HouseholdLocationTools.ReadTool, arguments = new { } },
                    }),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", DevTokens.Mint(options, subject));
                request.Headers.Accept.ParseAdd("application/json, text/event-stream");

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
                var stream = await response.Content.ReadAsStringAsync();
                var eventData = stream.Split('\n').Last(line => line.StartsWith("data:", StringComparison.Ordinal));
                using var message = JsonDocument.Parse(eventData[5..].Trim());
                var result = message.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out var error) && error.GetBoolean(), result.GetRawText());
                Assert.True(response.Headers.CacheControl?.NoStore, "Location MCP replies must be marked no-store.");

                using var location = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
                var member = Assert.Single(location.RootElement.GetProperty("members").EnumerateArray());
                Assert.Equal(person.Id, member.GetProperty("personId").GetGuid());
                Assert.Equal("off", member.GetProperty("status").GetString());
            }
            finally
            {
                if (!gateway.HasExited)
                    gateway.Kill(entireProcessTree: true);
                await gateway.WaitForExitAsync();
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
