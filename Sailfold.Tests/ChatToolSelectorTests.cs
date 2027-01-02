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
    private const string QuestionsVariable = "SAILFOLD_SELECT_QUESTIONS";

    /// <summary>When set with <see cref="QuestionsVariable">QuestionsVariable</see>, where the choices are written.</summary>
    private const string OutputVariable = "SAILFOLD_SELECT_OUT";

    /// <summary>When set, the number of tools offered in the written choices.</summary>
    private const string LimitVariable = "SAILFOLD_SELECT_LIMIT";

    private static readonly IReadOnlyList<Tool> Registered = Register();
    private static readonly GatewayOptions Config = new()
    {
        PetCareShareOwner = "issuer|owner",
        HostWatch = new() { Administrators = ["issuer|owner"] },
    };

    private static IReadOnlyList<Tool> Register()
    {
        var services = new ServiceCollection();
        services.AddMcpServer().WithGatewayTools(smartHomeEnabled: true)
            .WithTools<HostedPetAskTools>().WithTools<LocalPetAskTools>();
        using var provider = services.BuildServiceProvider();
        return provider.GetServices<McpServerTool>().Select(tool => tool.ProtocolTool).ToList();
    }

    private static DefaultHttpContext Member(string? access, bool web = true, bool mobile = false)
    {
        var claims = new List<Claim> { new("iss", "issuer"), new("sub", "owner") };
        if (access is not null)
            claims.Add(new Claim(GatewayPolicy.AccessClaim, access));
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        if (web)
            context.Features.Set(new BrowserSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        if (mobile)
            context.Features.Set(new MobileSession(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        return context;
    }

    private static readonly ChatToolSelector.Member Everything = new(IsAdult: true, IsSmartHomeOwner: true);

    private static List<string> Choose(
        string question,
        string? access = "read",
        int limit = ChatToolSelector.MaxTools,
        bool web = true,
        ChatToolSelector.Member? member = null,
        bool mobile = false
    ) =>
        ChatToolSelector
            .Select(question, Registered, Config, Member(access, web, mobile), member ?? Everything, limit)
            .Select(t => t.Name)
            .ToList();

    private static bool Changes(string name) =>
        GatewayMutationPolicy.Classify(name) is not null || !GatewayPolicy.Allows("read", name);

    private sealed record Question(string Id, string Text, string[][] Needed, string[] Forbidden, string Profile);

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
                    : [],
                item.TryGetProperty("forbidden", out var forbidden)
                    ? forbidden.EnumerateArray().Select(value => value.GetString()!).ToArray()
                    : [],
                item.TryGetProperty("profile", out var profile) ? profile.GetString()! : "web"
            ))
            .ToList();
    }

    private static IReadOnlyList<Question> HeldOut()
    {
        return Read(Path.Combine(TestRepository.Root(), "scripts", "chat-eval", "heldout.json"));
    }

    private static List<string> Choose(Question question, int limit = ChatToolSelector.MaxTools) =>
        question.Profile switch
        {
            "web" => Choose(question.Text, limit: limit),
            "web-writer" => Choose(question.Text, access: "write", limit: limit),
            "mobile" => Choose(question.Text, limit: limit, web: false, mobile: true),
            "child" => Choose(question.Text, limit: limit, member: new(IsAdult: false, IsSmartHomeOwner: false)),
            "adult-non-owner" => Choose(question.Text, limit: limit, member: new(IsAdult: true, IsSmartHomeOwner: false)),
            "connector" => Choose(question.Text, limit: limit, web: false),
            "no-access" => Choose(question.Text, access: null, limit: limit),
            _ => throw new InvalidOperationException(
                $"Held-out question '{question.Id}' has an unknown profile '{question.Profile}'. Use a supported synthetic profile."
            ),
        };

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
        Assert.DoesNotContain("list_sailfold_actions", connector);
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

    /// <summary>Common verb inflections can bring the relevant subject to the front of a short list.</summary>
    [Theory]
    [InlineData("I've started practicing piano each morning.", "list_goals")]
    [InlineData("We've been driving since dawn.", "list_vehicles")]
    public void Matches_present_participles_of_verbs_ending_in_e(string question, string expected)
    {
        Assert.Equal(expected, Assert.Single(Choose(question, limit: 1)));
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

    /// <summary>The inventory, Gateway eligibility and selector topics cover the same read tools.</summary>
    [Fact]
    public void Every_read_tool_belongs_to_a_topic()
    {
        var listed = ChatToolSelector.Topics.SelectMany(t => t.Main.Concat(t.Other)).ToHashSet();
        var browser = Member("write");
        var phone = Member("write", web: false, mobile: true);
        var reads = Registered
            .Where(t =>
                ChatToolSelector.MayOffer(t, Config, browser, Everything)
                || ChatToolSelector.MayOffer(t, Config, phone, Everything)
            )
            .Select(t => t.Name)
            .ToHashSet();
        var documentedReads = McpToolDocumentTests.ChatEligibility()
            .Where(tool => tool.Value is "Member-safe read" or "Side-effecting read")
            .Select(tool => tool.Key)
            .ToHashSet();
        Assert.Equal(reads.Order(), listed.Order());
        Assert.Equal(reads.Order(), documentedReads.Order());
    }

    /// <summary>Administrator diagnostics remain direct MCP tools even when the administrator uses chat.</summary>
    [Fact]
    public void Host_diagnostics_are_excluded_even_for_the_operator()
    {
        var browser = Member("write");
        foreach (var tool in Registered.Where(t => HostStatusTools.IsOperatorTool(t.Name)))
        {
            Assert.True(GatewayPolicy.MayCall(Config, browser, tool.Name), tool.Name);
            Assert.False(ChatToolSelector.MayOffer(tool, Config, browser, Everything), tool.Name);
        }
    }

    /// <summary>Location grants cannot give GuardianAI a view of member observations or proximity.</summary>
    [Fact]
    public void Household_location_reads_are_for_direct_calls()
    {
        var browser = Member("write");
        foreach (var name in new[] { HouseholdLocationTools.ReadTool, HouseholdLocationTools.ProximityTool })
        {
            var tool = Assert.Single(Registered, candidate => candidate.Name == name);
            Assert.True(GatewayPolicy.MayCall(Config, browser, name));
            Assert.False(ChatToolSelector.MayOffer(tool, Config, browser, Everything));
        }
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
        var offered = questions.ToDictionary(q => q.Id, q => Choose(q).ToHashSet(), StringComparer.Ordinal);
        var positive = questions.Where(q => q.Needed.Length > 0).ToList();
        var missed = positive
            .Where(q => !q.Needed.All(group => group.Any(offered[q.Id].Contains)))
            .Select(q => q.Id).ToList();
        Assert.True(
            missed.Count <= positive.Count / 20,
            $"Missed {missed.Count} of {positive.Count} positive held-out questions: {string.Join(", ", missed)}. See scripts/chat-eval/README.md."
        );

        foreach (var question in questions)
        {
            var forbidden = question.Forbidden.Intersect(offered[question.Id]).ToList();
            Assert.True(
                forbidden.Count == 0,
                $"'{question.Id}' offered forbidden tools: {string.Join(", ", forbidden)}. Apply the member's chat and direct-call eligibility before selection."
            );
        }

        var covered = positive.SelectMany(q =>
            q.Needed.Where(group => group.Length == 1 && offered[q.Id].Contains(group[0])).Select(group => group[0])
        );
        var uncovered = McpToolDocumentTests.ChatEligibility()
            .Where(tool => tool.Value is "Member-safe read" or "Side-effecting read")
            .Select(tool => tool.Key)
            .Except(covered, StringComparer.Ordinal)
            .Order()
            .ToList();
        Assert.True(
            uncovered.Count == 0,
            $"No held-out case explicitly requires and receives: {string.Join(", ", uncovered)}. Add a synthetic case for each supported tool."
        );
    }

    /// <summary>
    /// Writes the chosen tools for the questions in <c>SAILFOLD_SELECT_QUESTIONS</c> to <c>SAILFOLD_SELECT_OUT</c>, for
    /// <c>scripts/chat-eval</c>. Skipped unless both are set.
    /// </summary>
    [Fact]
    public void Exports_choices_for_the_evaluation_script()
    {
        var input = Environment.GetEnvironmentVariable(QuestionsVariable);
        var output = Environment.GetEnvironmentVariable(OutputVariable);
        Assert.SkipWhen(
            string.IsNullOrWhiteSpace(input) || string.IsNullOrWhiteSpace(output),
            $"Set {QuestionsVariable} and {OutputVariable} to export tool choices for scripts/chat-eval.");
        var limit = int.TryParse(Environment.GetEnvironmentVariable(LimitVariable), out var set)
            ? set
            : ChatToolSelector.MaxTools;
        var choices = Read(input!).ToDictionary(q => q.Id, q => Choose(q, limit));
        File.WriteAllText(output!, JsonSerializer.Serialize(choices));
    }
}
