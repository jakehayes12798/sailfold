using System.Security.Claims;
using System.Text.Json;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Sailfold.Tests;

/// <summary>
/// Which tools chat offers for a question, over the gateway's real tool definitions with every Lens enabled. Pure, no database:
/// tools are described but never invoked. The questions are synthetic.
/// </summary>
public class ChatToolSelectorTests
{
    /// <summary>When set, a JSON file of <c>{id, question}</c> objects to choose tools for.</summary>
    private const string QuestionsVariable = "GUARDIANEYE_SELECT_QUESTIONS";

    /// <summary>When set with <see cref="QuestionsVariable">QuestionsVariable</see>, where the choices are written.</summary>
    private const string OutputVariable = "GUARDIANEYE_SELECT_OUT";

    /// <summary>When set, the number of tools offered in the written choices.</summary>
    private const string LimitVariable = "GUARDIANEYE_SELECT_LIMIT";

    private static readonly IReadOnlyList<Tool> Registered = Register();
    private static readonly GatewayOptions Config = new() { PetCareShareOwner = "issuer|owner" };

    private static IReadOnlyList<Tool> Register()
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithGatewayTools(smartHomeEnabled: true).WithTools<HostedPetAskTools>();
        using var provider = services.BuildServiceProvider();
        return provider.GetServices<McpServerTool>().Select(tool => tool.ProtocolTool).ToList();
    }

    private static DefaultHttpContext Member(string? access, bool web = true)
    {
        var claims = new List<Claim> { new("iss", "issuer"), new("sub", "owner") };
        if (access is not null)
            claims.Add(new Claim(GatewayPolicy.AccessClaim, access));
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        if (web)
            context.Features.Set(new BrowserSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        return context;
    }

    private static readonly ChatToolSelector.Member Everything = new(IsAdult: true, IsSmartHomeOwner: true);

    private static List<string> Choose(
        string question,
        string? access = "read",
        int limit = ChatToolSelector.MaxTools,
        bool web = true,
        ChatToolSelector.Member? member = null
    ) =>
        ChatToolSelector
            .Select(question, Registered, Config, Member(access, web), member ?? Everything, limit)
            .Select(t => t.Name)
            .ToList();

    private static bool Changes(string name) =>
        GatewayMutationPolicy.Classify(name) is not null || !GatewayPolicy.Allows("read", name);

    private sealed record Question(string Id, string Text, string[][] Needed);

    private static IReadOnlyList<Question> Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document
            .RootElement.EnumerateArray()
            .Select(item => new Question(
                item.GetProperty("id").GetString()!,
                item.GetProperty("question").GetString()!,
                item.TryGetProperty("needed", out var needed)
                    ? needed.EnumerateArray().Select(g => g.EnumerateArray().Select(n => n.GetString()!).ToArray()).ToArray()
                    : []
            ))
            .ToList();
    }

    private static IReadOnlyList<Question> HeldOut()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Sailfold.slnx")))
            folder = folder.Parent;
        Assert.NotNull(folder);
        return Read(Path.Combine(folder.FullName, "scripts", "chat-eval", "heldout.json"));
    }

    /// <summary>Neither a read-only member nor one who may write is ever offered a tool that changes data.</summary>
    /// <param name="access">The member's access level.</param>
    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    public void No_member_is_offered_a_write_tool(string access)
    {
        string[] questions =
        [
            "Record that the dog weighed 20 kg and delete the old weight",
            "Share my health records, remind me to pay the water bill and disconnect the mailbox",
            "Add a car, create a goal, save the weather location and revoke the pet link",
            .. HeldOut().Select(q => q.Text),
        ];
        Assert.All(questions, question =>
        {
            var offered = Choose(question, access, ChatToolSelector.MaxTools);
            Assert.NotEmpty(offered);
            Assert.DoesNotContain(offered, Changes);
        });
    }

    /// <summary>A caller with no access level is offered nothing.</summary>
    [Fact]
    public void Caller_without_access_is_offered_nothing() => Assert.Empty(Choose("What pets do we have?", access: null));

    /// <summary>Tools that need an app session, or send data to an outside provider, are never offered to a caller without one.</summary>
    [Fact]
    public void Session_rules_and_outside_providers_are_respected()
    {
        const string question = "What happened recently, which actions are pending and what about my dog?";
        var web = Choose(question, "write", ChatToolSelector.MaxTools);
        Assert.Contains("list_activity_events", web);
        Assert.DoesNotContain(HostedPetAskTools.ToolName, web);
        Assert.DoesNotContain("list_mobile_devices", web);
        var connector = Choose(question, "write", ChatToolSelector.MaxTools, web: false);
        Assert.DoesNotContain("list_activity_events", connector);
        Assert.DoesNotContain("list_guardianeye_actions", connector);
    }

    /// <summary>Tools a Lens refuses to a member as a whole are not offered to that member.</summary>
    [Fact]
    public void Lens_rules_are_respected()
    {
        const string question = "What is the electric bill, and which home sensors could we add?";
        var all = Choose(question);
        Assert.Contains("list_bill_history", all);
        Assert.Contains("list_home_assistant_entities", all);
        var neither = Choose(question, member: new(IsAdult: false, IsSmartHomeOwner: false));
        Assert.DoesNotContain("list_bill_history", neither);
        Assert.DoesNotContain("list_home_assistant_entities", neither);
    }

    /// <summary>A question that mentions every subject still stays within the limit, with no tool offered twice.</summary>
    /// <param name="limit">The limit asked for.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(ChatToolSelector.MaxTools)]
    public void Offers_no_more_than_the_limit(int limit)
    {
        var everything = string.Join(' ', ChatToolSelector.Topics.SelectMany(t => t.Words));
        var offered = Choose(everything, "write", limit);
        Assert.Equal(limit, offered.Count);
        Assert.Equal(offered.Count, offered.Distinct().Count());
    }

    /// <summary>A blank question and an out-of-range limit are refused with a message that says what to do.</summary>
    [Fact]
    public void Refuses_bad_input()
    {
        var blank = Assert.Throws<ArgumentException>(() => Choose("  "));
        Assert.Contains("Send the member's question", blank.Message, StringComparison.Ordinal);
        foreach (var limit in new[] { 0, ChatToolSelector.MaxTools + 1 })
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => Choose("pets", limit: limit));
            Assert.Contains("from 1 to 40", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>A new read tool cannot be forgotten: each belongs to a subject, and each subject names real tools.</summary>
    [Fact]
    public void Every_read_tool_belongs_to_a_topic()
    {
        var listed = ChatToolSelector.Topics.SelectMany(t => t.Main.Concat(t.Other)).ToHashSet();
        var registered = Registered.Select(t => t.Name).ToHashSet();
        Assert.Empty(listed.Except(registered));
        var phone = Member("write", web: false);
        phone.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        var reads = Registered
            .Where(t =>
                ChatToolSelector.MayOffer(t, Config, Member("write"), Everything)
                || ChatToolSelector.MayOffer(t, Config, phone, Everything)
            )
            .Select(t => t.Name)
            .ToList();
        Assert.Empty(reads.Except(listed));
    }

    /// <summary>
    /// The held-out questions were written without sight of the selector. Do not tune the selector to the ones it misses: that
    /// makes the figure meaningless. Write a new set instead.
    /// </summary>
    [Fact]
    public void Held_out_questions_include_the_needed_tool_at_least_95_percent_of_the_time()
    {
        var questions = HeldOut();
        Assert.True(questions.Count >= 50);
        var missed = questions
            .Where(q =>
            {
                var offered = Choose(q.Text);
                return !q.Needed.All(group => group.Any(offered.Contains));
            })
            .Select(q => q.Id)
            .ToList();
        Assert.True(
            missed.Count <= questions.Count / 20,
            $"Missed {missed.Count} of {questions.Count} held-out questions: {string.Join(", ", missed)}. See scripts/chat-eval/README.md."
        );
    }

    /// <summary>
    /// Writes the chosen tools for the questions in <c>GUARDIANEYE_SELECT_QUESTIONS</c> to <c>GUARDIANEYE_SELECT_OUT</c>, for
    /// <c>scripts/chat-eval</c>. Does nothing unless both are set.
    /// </summary>
    [Fact]
    public void Exports_choices_for_the_evaluation_script()
    {
        var input = Environment.GetEnvironmentVariable(QuestionsVariable);
        var output = Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output))
            return;
        var limit = int.TryParse(Environment.GetEnvironmentVariable(LimitVariable), out var set)
            ? set
            : ChatToolSelector.MaxTools;
        var choices = Read(input).ToDictionary(q => q.Id, q => Choose(q.Text, limit: limit));
        File.WriteAllText(output, JsonSerializer.Serialize(choices));
    }
}
