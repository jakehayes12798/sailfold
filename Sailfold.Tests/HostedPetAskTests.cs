using System.Net;
using System.Text.Json;
using Sailfold.Core.Tools;
using Sailfold.Gateway;
using Sailfold.Lens.Pets.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>Tests selected-pet authorization and the external provider boundary with synthetic facts.</summary>
public sealed class HostedPetAskTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly Uri Provider = new(
        "https://models.example.invalid/v1/chat/completions"
    );

    /// <summary>Missing configuration is inert and invalid endpoints are rejected before reading a secret.</summary>
    [Fact]
    public void Unconfigured_and_unsafe_provider_settings_do_not_load_credentials()
    {
        var called = false;
        string? ReadSecret(string _)
        {
            called = true;
            return null;
        }
        Assert.Null(HostedPetModel.Load(new ConfigurationBuilder().Build(), ReadSecret));
        Assert.Null(HostedPetModel.Load(Config(Provider.AbsoluteUri, enabled: false), ReadSecret));
        foreach (
            var endpoint in new[]
            {
                "http://models.example.invalid/v1/chat/completions",
                "https://embedded@models.example.invalid/v1/chat/completions",
                "https://models.example.invalid/v1/chat/completions?embedded=1",
                "https://models.example.invalid/v1/chat/completions#fragment",
                "https://models.example.invalid/v1/unrelated",
            }
        )
        {
            var configuration = Config(endpoint);
            var error = Assert.Throws<InvalidOperationException>(() =>
                HostedPetModel.Load(configuration, ReadSecret)
            );
            Assert.Contains("Endpoint", error.Message);
            Assert.DoesNotContain(endpoint, error.Message);
        }
        Assert.False(called);
    }

    /// <summary>Native session and consent failures do not query a pet or contact the model.</summary>
    [Fact]
    public async Task Native_session_consent_and_valid_arguments_are_required_before_disclosure()
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        using var handler = new Recorder(
            (_, _) => throw new InvalidOperationException("Unexpected HTTP request.")
        );
        using var client = new HttpClient(handler);
        var tool = new HostedPetAskTools(http, null!, Model(client));
        var noSession = await Assert.ThrowsAsync<McpException>(() =>
            tool.Ask(Guid.NewGuid(), "Example?", true, null, default)
        );
        Assert.Contains("active native session", noSession.Message);
        http.HttpContext.Features.Set(
            new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())
        );
        Assert.True(GatewayPolicy.Allows("read", HostedPetAskTools.ToolName));
        Assert.False(SessionToolFilter.Available(new DefaultHttpContext(), HostedPetAskTools.ToolName));
        Assert.True(SessionToolFilter.Available(http.HttpContext, HostedPetAskTools.ToolName));
        foreach (
            var input in new[]
            {
                (Guid.NewGuid(), "Example?", false, "hosted sharing was not approved"),
                (Guid.Empty, "Example?", true, "No pet was selected"),
                (Guid.NewGuid(), " ", true, "600 characters"),
                (Guid.NewGuid(), new string('x', 601), true, "600 characters"),
            }
        )
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                tool.Ask(input.Item1, input.Item2, input.Item3, null, default)
            );
            Assert.Contains(input.Item4, error.Message);
        }
        Assert.Equal(0, handler.Calls);
    }

    /// <summary>The projection keeps useful care facts and omits identifiers, names and notes.</summary>
    [Fact]
    public void Exports_only_whitelisted_selected_pet_facts()
    {
        var id = Guid.NewGuid();
        var source = JsonSerializer.Serialize(
            new
            {
                profile = new
                {
                    id,
                    name = "Private fixture name",
                    species = "Synthetic species",
                    breed = new string('x', 130),
                    notes = "Private fixture note",
                    microchip = "Synthetic chip identifier",
                },
                visits = Enumerable
                    .Range(1, 11)
                    .Select(day => new
                    {
                        date = new DateOnly(2025, 1, day),
                        clinic = "Fixture clinic",
                        notes = "Fixture visit notes",
                    }),
                vaccinations = new[]
                {
                    new
                    {
                        vaccine = "Fixture vaccination",
                        administeredOn = new DateOnly(2025, 1, 1),
                    },
                },
                latestMeasurements = new[]
                {
                    new
                    {
                        kind = "weight",
                        value = 4.5,
                        unit = "kg",
                    },
                },
                conditions = new[] { "private fixture condition" },
            }
        );
        var exported = HostedPetFacts.Project(id, source);
        using var facts = JsonDocument.Parse(exported);
        Assert.Equal(10, facts.RootElement.GetProperty("visits").GetArrayLength());
        Assert.Equal(
            100,
            facts.RootElement.GetProperty("profile").GetProperty("breed").GetString()!.Length
        );
        Assert.Contains("Fixture vaccination", exported);
        Assert.Contains("4.5", exported);
        foreach (
            var excluded in new[]
            {
                "Private fixture",
                "Synthetic chip",
                "Fixture clinic",
                "visit notes",
                "fixture condition",
                id.ToString(),
            }
        )
            Assert.DoesNotContain(excluded, exported);
        Assert.Throws<ToolException>(() => HostedPetFacts.Project(Guid.NewGuid(), source));
    }

    /// <summary>A selected record is checked by the existing Pets tools before the only outbound request.</summary>
    [DbFact]
    public async Task Authorized_pet_answer_uses_signed_session_exact_pet_and_minimal_context()
    {
        var tools = fixture.Get<PetsTools>();
        var selected = $"Selected-{Guid.NewGuid():N}";
        var other = $"Different-{Guid.NewGuid():N}";
        await tools.AddPet(selected, "Cat");
        await tools.AddPet(other, "Dog");
        using var list = JsonDocument.Parse(await tools.ListPets());
        var petId = list
            .RootElement.EnumerateArray()
            .Single(row => row.GetProperty("name").GetString() == selected)
            .GetProperty("id")
            .GetGuid();
        using var capture = new Recorder(
            async (request, ct) =>
            {
                Assert.Equal(Provider, request.RequestUri);
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal("fixture-credential", request.Headers.Authorization?.Parameter);
                var data = await request.Content!.ReadAsStringAsync(ct);
                using var outgoing = JsonDocument.Parse(data);
                Assert.False(outgoing.RootElement.GetProperty("store").GetBoolean());
                Assert.False(outgoing.RootElement.TryGetProperty("tools", out _));
                Assert.Contains("Cat", data);
                Assert.Contains("Last visit?", data);
                Assert.DoesNotContain("Dog", data);
                Assert.DoesNotContain(selected, data);
                Assert.DoesNotContain(other, data);
                Assert.DoesNotContain(petId.ToString(), data);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"choices":[{"message":{"content":"Fixture model answer"}}]}"""
                    ),
                };
            }
        );
        using var client = new HttpClient(capture);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Features.Set(
            new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())
        );
        var hosted = new HostedPetAskTools(http, tools, Model(client));
        await Assert.ThrowsAsync<McpException>(() =>
            hosted.Ask(Guid.NewGuid(), "Last visit?", true, null, default)
        );
        Assert.Equal(0, capture.Calls);
        using var result = JsonDocument.Parse(
            await hosted.Ask(petId, "Last visit?", true, null, default)
        );
        Assert.Equal(1, capture.Calls);
        Assert.Equal(petId, result.RootElement.GetProperty("petId").GetGuid());
        Assert.Equal("Fixture model answer", result.RootElement.GetProperty("answer").GetString());
        Assert.Equal("Selected pet record", result.RootElement.GetProperty("source").GetString());
    }

    /// <summary>Invalid or failed provider replies do not surface upstream body text.</summary>
    [Theory]
    [InlineData(429, "HTTP 429")]
    [InlineData(200, "no usable answer")]
    public async Task Provider_failure_keeps_raw_body_out_of_the_message(
        int status,
        string expected
    )
    {
        using var handler = new Recorder(
            (_, _) =>
                Task.FromResult(
                    new HttpResponseMessage((HttpStatusCode)status)
                    {
                        Content = new StringContent("private synthetic provider response"),
                    }
                )
        );
        using var client = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<ToolException>(() =>
            Model(client).AskAsync("Question?", [], "{}", default)
        );
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("private synthetic", error.Message);
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>A follow-up carries earlier turns to the provider with the same pet's facts only.</summary>
    [DbFact]
    public async Task Follow_up_keeps_the_same_pet_and_unauthorized_pets_return_nothing()
    {
        var tools = fixture.Get<PetsTools>();
        var selected = $"Selected-{Guid.NewGuid():N}";
        await tools.AddPet(selected, "Cat");
        using var list = JsonDocument.Parse(await tools.ListPets());
        var petId = list
            .RootElement.EnumerateArray()
            .Single(row => row.GetProperty("name").GetString() == selected)
            .GetProperty("id")
            .GetGuid();
        string? body = null;
        using var capture = new Recorder(
            async (request, ct) =>
            {
                body = await request.Content!.ReadAsStringAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"choices":[{"message":{"content":"Fixture follow-up answer"}}]}"""
                    ),
                };
            }
        );
        using var client = new HttpClient(capture);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Features.Set(
            new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())
        );
        var hosted = new HostedPetAskTools(http, tools, Model(client));
        HostedPetTurn[] history = [new("When was the last visit?", "Fixture earlier answer")];

        using var result = JsonDocument.Parse(
            await hosted.Ask(petId, "What about rabies?", true, history, default)
        );
        Assert.Equal(petId, result.RootElement.GetProperty("petId").GetGuid());
        Assert.Contains("What about rabies?", body);
        Assert.Contains("Fixture earlier answer", body);
        Assert.Contains("Cat", body);
        Assert.DoesNotContain(selected, body);

        body = null;
        await Assert.ThrowsAsync<McpException>(() =>
            hosted.Ask(Guid.NewGuid(), "What about rabies?", true, history, default)
        );
        Assert.Null(body);
        Assert.Equal(1, capture.Calls);
    }

    /// <summary>Oversized or malformed history is rejected before any pet lookup or provider call.</summary>
    [Fact]
    public async Task Invalid_history_is_rejected_before_disclosure()
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Features.Set(
            new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())
        );
        using var handler = new Recorder(
            (_, _) => throw new InvalidOperationException("Unexpected HTTP request.")
        );
        using var client = new HttpClient(handler);
        var tool = new HostedPetAskTools(http, null!, Model(client));
        var tooMany = Enumerable.Repeat(new HostedPetTurn("Q?", "A"), 7).ToArray();
        var longAnswer = new[] { new HostedPetTurn("Q?", new string('x', 1001)) };
        var blank = new[] { new HostedPetTurn(" ", "A") };
        foreach (var history in new[] { tooMany, longAnswer, blank })
        {
            var error = await Assert.ThrowsAsync<McpException>(() =>
                tool.Ask(Guid.NewGuid(), "Next?", true, history, default)
            );
            Assert.Contains("Start a new conversation", error.Message);
        }
        Assert.Equal(0, handler.Calls);
    }

    private static HostedPetModel Model(HttpClient http) =>
        new(http, Provider, "fixture-model", "fixture-credential");

    private static IConfiguration Config(string endpoint, bool enabled = true) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Sailfold:HostedPetAsk:Endpoint"] = endpoint,
                    ["Sailfold:HostedPetAsk:Enabled"] = enabled.ToString(),
                    ["Sailfold:HostedPetAsk:Model"] = "fixture-model",
                    ["Sailfold:HostedPetAsk:ApiKeySecretId"] =
                        "11111111-1111-4111-8111-111111111111",
                }
            )
            .Build();

    private sealed class Recorder(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response
    ) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return response(request, cancellationToken);
        }
    }
}
