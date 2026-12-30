using System.Net;
using Sailfold.Core.Tools;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;

namespace Sailfold.Tests;

/// <summary>Verifies local-only pet Ask routing using a scripted model and synthetic context.</summary>
public sealed class LocalPetAskTests
{
    private static readonly LocalChatOptions Options =
        new(new Uri("http://127.0.0.1:11434"), "synthetic", 16384, TimeSpan.FromSeconds(5), false);

    /// <summary>Selected-pet chat is native only, and general chat cannot call it recursively.</summary>
    [Fact]
    public void Selected_pet_ask_is_an_app_only_read()
    {
        var phone = LocalChatTests.Member("read");
        phone.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        Assert.True(GatewayPolicy.Allows("read", LocalPetAskTools.ToolName));
        Assert.True(SessionToolFilter.Available(phone, LocalPetAskTools.ToolName));
        Assert.False(SessionToolFilter.Available(new DefaultHttpContext(), LocalPetAskTools.ToolName));
        Assert.False(ChatToolSelector.MayOffer(new ModelContextProtocol.Protocol.Tool
        {
            Name = LocalPetAskTools.ToolName,
            InputSchema = System.Text.Json.JsonSerializer.SerializeToElement(new { type = "object" }),
            Annotations = new() { ReadOnlyHint = true },
        }, new GatewayOptions(), phone, new(true, true)));
    }

    /// <summary>The local model receives the bounded context and has no callable tools.</summary>
    [Fact]
    public async Task The_selected_pet_question_uses_loopback_without_tools()
    {
        using var model = new LocalChatTests.FakeModel().Says("Synthetic pet answer.");
        using var client = new HttpClient(model);
        var answer = await LocalPetAskTools.AnswerAsync(new LocalChatModel(client, Options), Options,
            "Synthetic question?", [], "{\"species\":\"synthetic\"}", CancellationToken.None);
        Assert.Equal("Synthetic pet answer.", answer);
        Assert.Equal(new Uri("http://127.0.0.1:11434/api/chat"), Assert.Single(model.Addresses));
        Assert.Empty(model.Offered);
        Assert.Contains("Synthetic question?", Assert.Single(model.Requests).ToJsonString());
    }

    /// <summary>Refusing an Ollama remote model sends neither the question nor the facts.</summary>
    [Fact]
    public async Task A_cloud_model_is_refused_before_pet_data_is_sent()
    {
        using var model = new LocalChatTests.FakeModel { Show = """{"remote_model":"synthetic:cloud"}""" };
        using var client = new HttpClient(model);
        await Assert.ThrowsAsync<ToolException>(() => LocalPetAskTools.AnswerAsync(
            new LocalChatModel(client, Options), Options, "Synthetic question?", [], "synthetic", CancellationToken.None));
        Assert.Empty(model.Requests);
    }

    /// <summary>A refused local request fails after the loopback call without trying another provider.</summary>
    [Fact]
    public async Task A_local_failure_has_no_provider_fallback()
    {
        using var model = new LocalChatTests.FakeModel().Returns(HttpStatusCode.ServiceUnavailable, "{}");
        using var client = new HttpClient(model);
        var error = await Assert.ThrowsAsync<ToolException>(() => LocalPetAskTools.AnswerAsync(
            new LocalChatModel(client, Options), Options, "Synthetic question?", [], "synthetic", CancellationToken.None));
        Assert.Contains("503", error.Message);
        Assert.Equal(new Uri("http://127.0.0.1:11434/api/chat"), Assert.Single(model.Addresses));
    }
}
