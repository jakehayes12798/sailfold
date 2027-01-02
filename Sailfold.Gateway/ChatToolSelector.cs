using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace Sailfold.Gateway;

/// <summary>
/// Chooses the few read tools to offer a local chat model for one question. A small model does worse when it is offered every
/// tool, so the choice is made here, on the server, from the words of the question. Only read tools the signed-in member may
/// call are ever candidates.
/// </summary>
/// <remarks>
/// The order is: every tool of each topic the question mentions, then each topic's main tools (so a question that names no
/// topic can still be answered), then the tools whose descriptions share the most words with the question. Measured by
/// <c>scripts/chat-eval/selection.py</c>.
/// <para>
/// "Read" means a read tool of the gateway, not a tool without any effect. Mail and weather reads send the search or place to
/// that provider, and the reminder reads refresh stored reminder rows for a caller who may change them. A chat that runs the chosen tools has to allow for both.
/// </para>
/// </remarks>
internal static partial class ChatToolSelector
{
    /// <summary>The most tools ever offered for one question.</summary>
    internal const int MaxTools = 40;

    /// <summary>What a Lens itself requires of the member, beyond the gateway's rules. Both fail closed.</summary>
    /// <param name="IsAdult">Whether the member is an adult, who alone may read stored bill history.</param>
    /// <param name="IsSmartHomeOwner">Whether the member is the configured smart home owner, who alone may list hub entities.</param>
    internal sealed record Member(bool IsAdult, bool IsSmartHomeOwner);

    /// <summary>One subject a question can be about.</summary>
    /// <param name="Words">Single words and phrases that show a question is about this subject.</param>
    /// <param name="Main">Tools offered even when the question does not mention the subject, while there is room.</param>
    /// <param name="Other">The subject's remaining tools.</param>
    internal sealed record Topic(string[] Words, string[] Main, string[] Other);

    /// <summary>Every subject, with the read tools that belong to it. A read tool may belong to more than one.</summary>
    internal static readonly IReadOnlyList<Topic> Topics =
    [
        // Pets
        new(
            Split("pet cat dog kitten puppy vet veterinary breed microchip chip rabies fvrcp distemper flea tick heartworm neuter spay paw litter groom"),
            ["list_pets", "get_pet_record"],
            ["get_upcoming_due", "get_measurement_history", "list_documents", "export_pet_fhir", "list_attachments", "get_attachment"]
        ),
        // Health
        new(
            Split("health medical doctor dr nurse hospital clinic medication medicine med pill prescription dose allergy allergic vaccine vaccination immunization shot booster lab test result bloodwork blood cholesterol glucose a1c vitamin diagnosis condition problem surgery procedure appointment checkup physical dentist dental pressure pulse bmi symptom sick illness patient provider portal referral"),
            ["search_health_records", "get_current_health_list", "list_health_people"],
            ["get_health_record", "get_health_reminders", "get_lab_orders", "list_health_documents", "list_health_providers", "list_connectable_health_systems", "get_conflicts"]
        ),
        new(
            ["share", "sharing", "access", "accessed", "looked at", "viewed", "guardian", "see my", "who can", "who has"],
            [],
            ["list_health_shares", "get_health_access_log", "list_finance_shares"]
        ),
        // Finance
        new(
            Split("money bank account balance checking savings card credit debit transaction purchase spend spent spending pay paid payment charge charged deposit paycheck income budget cost expense afford merchant store bought buy dollar plaid"),
            ["list_finance_accounts", "get_account_balances", "get_transactions", "get_spending_summary"],
            ["list_finance_shares", "list_plaid_connections", "list_recurring_charges"]
        ),
        new(
            Split("subscription recurring renew renewal monthly membership streaming price"),
            ["list_recurring_charges"],
            ["get_recurring_charge_history", "get_transactions"]
        ),
        new(
            Split("invest investment stock fund retirement 401k ira brokerage portfolio holding share"),
            [],
            ["list_investment_holdings", "list_finance_accounts"]
        ),
        new(
            ["credit report", "credit score", "credit history", "debt", "loan", "mortgage", "owe", "owed", "liability", "liabilities", "bureau", "equifax", "experian", "transunion", "inquiry", "collections", "credit limit", "apr", "lender"],
            ["list_liabilities"],
            ["list_credit_reports", "get_credit_report_data", "search_credit_report_data", "get_liability_history"]
        ),
        new(
            Split("bill due utility electric electricity water gas internet phone trash sewer insurance premium rent"),
            ["list_bill_history"],
            ["get_transactions", "list_recurring_charges", "get_spending_summary"]
        ),
        // Mail
        new(
            Split("email mail mailbox inbox gmail message sent wrote reply receipt confirmation newsletter attachment order shipped delivery"),
            ["search_email", "list_mailboxes"],
            ["get_email_message"]
        ),
        // Goals
        new(
            ["goal", "goals", "habit", "streak", "check in", "check-in", "checkin", "on track", "progress", "target", "practice", "exercise", "workout", "run", "running", "reading", "meditate", "this week"],
            ["list_goals", "get_goal_progress"],
            ["list_goal_check_ins", "suggest_goal_check_ins"]
        ),
        // Vehicles
        new(
            Split("car truck van vehicle wagon suv sedan motorcycle trailer auto odometer mileage mile oil tire brake battery registration inspection plate vin recall mechanic repair service serviced drive driver"),
            ["list_vehicles", "get_vehicle_due"],
            ["get_vehicle_history", "get_vehicle_vin"]
        ),
        // Coordination
        new(
            ["todo", "to-do", "to do", "task", "chore", "commitment", "promise", "promised", "errand", "remind", "reminder", "due", "supposed to", "need to", "assigned", "deadline", "overdue", "coming up"],
            ["list_commitments"],
            ["get_commitment", "get_upcoming_due", "get_vehicle_due", "get_health_reminders"]
        ),
        // Wellness
        new(
            ["screen time", "screen", "app", "apps", "phone", "usage", "scrolling", "tiktok", "youtube", "instagram", "device", "android"],
            ["get_screen_time"],
            ["get_app_usage", "list_usage_devices", "list_mobile_devices"]
        ),
        // Weather
        new(
            Split("weather forecast rain snow storm temperature hot cold warm freeze frost wind sunny cloudy umbrella coat tornado flood heat humid degree outside"),
            ["get_weather_forecast", "list_weather_locations"],
            ["get_weather_alerts"]
        ),
        // Media
        new(
            Split("movie movies film show tv television watch watching episode season netflix hulu disney watchlist"),
            ["list_watch_list"],
            []
        ),
        // Smart home
        new(
            ["smart home", "home assistant", "thermostat", "light", "lights", "lamp", "door", "garage", "lock", "locked", "unlocked", "sensor", "switch", "plug", "camera", "motion", "humidity", "basement", "furnace", "leak", "left on", "turned on", "turned off", "inside"],
            ["get_smart_home_states"],
            ["get_smart_home_status", "get_smart_home_history", "get_smart_home_control", "list_home_assistant_entities"]
        ),
        // Call recordings
        new(
            ["call", "calls", "called", "recording", "recorded", "phone call", "spoke", "talked"],
            [],
            ["list_call_recordings"]
        ),
        // Photos
        new(
            Split("photo picture pic image snapshot attached attachment"),
            [],
            ["list_attachments", "get_attachment"]
        ),
        // What happened across Sailfold
        new(
            ["activity", "happened", "happening", "recently", "lately", "today", "yesterday", "timeline", "history", "notification", "notifications", "alert", "alerts", "new since", "catch me up", "changed"],
            ["list_timeline_events"],
            ["list_activity_events", "get_activity_notification_preferences", "list_sailfold_action_history", "get_weather_alerts"]
        ),
        new(
            ["approval", "approve", "approved", "denied", "pending", "confirm", "confirmed", "action", "actions", "monitor", "permission", "consent"],
            [],
            ["list_sailfold_actions", "list_sailfold_action_history", "get_mobile_authority"]
        ),
        // The launcher of the household's other apps
        new(
            ["launcher", "services", "service menu", "services menu", "other apps"],
            [],
            ["list_connected_services"]
        ),
        // Events the household's other apps sent in
        new(
            ["webhook", "webhooks", "from my apps", "from our apps", "app events", "system alert", "system alerts"],
            [],
            ["list_webhook_events", "get_webhook_setup"]
        ),
        // About Sailfold and the person asking
        new(
            ["sailfold", "version", "build", "update", "my name", "who am i", "signed in", "logged in"],
            [],
            ["get_sailfold_version", "get_my_first_name", "list_mobile_devices", "get_push_device_status"]
        ),
    ];

    /// <summary>Chooses the read tools to offer for one question.</summary>
    /// <param name="question">The member's question.</param>
    /// <param name="registered">Every tool registered on this host.</param>
    /// <param name="config">Gateway settings, which decide who may manage some tools.</param>
    /// <param name="http">The member's request, which carries their access level and session.</param>
    /// <param name="member">What the Lenses require of this member.</param>
    /// <param name="limit">The most tools to offer, from 1 to <see cref="MaxTools">MaxTools</see>, the default. At 30 the held-out set scored below its target.</param>
    /// <returns>The chosen tools, most likely first. Empty when the member may call no read tool.</returns>
    /// <exception cref="ArgumentException">The question is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is outside 1 to <see cref="MaxTools">MaxTools</see>.</exception>
    internal static IReadOnlyList<Tool> Select(
        string question,
        IEnumerable<Tool> registered,
        GatewayOptions config,
        HttpContext http,
        Member member,
        int limit = MaxTools
    )
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException(
                "Tools cannot be chosen because the question is blank. Send the member's question text.",
                nameof(question)
            );
        if (limit is < 1 or > MaxTools)
            throw new ArgumentOutOfRangeException(
                nameof(limit),
                limit,
                $"The number of tools to offer must be from 1 to {MaxTools}. Pass a value in that range."
            );

        var candidates = registered
            .Where(tool => MayOffer(tool, config, http, member))
            .ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        var words = Words(question);
        var text = " " + string.Join(' ', words) + " ";

        var chosen = new List<Tool>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Offer(IEnumerable<string> names)
        {
            foreach (var name in names)
                if (chosen.Count < limit && candidates.TryGetValue(name, out var tool) && seen.Add(name))
                    chosen.Add(tool);
        }

        var mentioned = Topics
            .Select(topic => (topic, score: topic.Words.Count(word => Mentions(text, word))))
            .Where(match => match.score > 0)
            .OrderByDescending(match => match.score)
            .Select(match => match.topic)
            .ToList();
        // Main tools of every mentioned topic come first, so a small limit cannot spend everything on one topic.
        foreach (var topic in mentioned)
            Offer(topic.Main);
        foreach (var topic in mentioned)
            Offer(topic.Other);
        foreach (var topic in Topics)
            Offer(topic.Main.Take(1));
        foreach (var topic in Topics)
            Offer(topic.Main);

        var meaningful = words.Where(word => word.Length > 3).ToHashSet(StringComparer.Ordinal);
        Offer(
            candidates
                .Values.OrderByDescending(tool => Words(tool.Description ?? "").Distinct().Count(meaningful.Contains))
                .ThenBy(tool => tool.Name, StringComparer.Ordinal)
                .Select(tool => tool.Name)
        );
        return chosen;
    }

    /// <summary>
    /// Whether chat may offer a member read tool under the chat eligibility and direct-call policies.
    /// </summary>
    /// <param name="tool">The registered tool.</param>
    /// <param name="config">Gateway settings.</param>
    /// <param name="http">The member's request.</param>
    /// <param name="member">What the Lenses require of this member.</param>
    /// <returns>Whether the tool may be offered.</returns>
    internal static bool MayOffer(Tool tool, GatewayOptions config, HttpContext http, Member member) =>
        GatewayPolicy.IsReadTool(tool.Name)
        && tool.Annotations?.ReadOnlyHint == true
        && GatewayMutationPolicy.Classify(tool.Name) is null
        && !HostStatusTools.IsOperatorTool(tool.Name)
        // Location grants apply to the map or an explicit feature purpose, never to chat.
        && tool.Name is not (HouseholdLocationTools.ReadTool or HouseholdLocationTools.ProximityTool)
        // The Lenses refuse these whole tools to other members.
        && (member.IsAdult || tool.Name != "list_bill_history")
        && (member.IsSmartHomeOwner || tool.Name != "list_home_assistant_entities")
        // Sends the question to a hosted model, which a local chat must not do.
        && tool.Name != HostedPetAskTools.ToolName
        && tool.Name != LocalPetAskTools.ToolName
        && GatewayPolicy.MayCall(config, http, tool.Name);

    private static List<string> Words(string text) =>
        WordPattern().Matches(text.ToLowerInvariant()).Select(match => match.Value).ToList();

    // Plurals and simple verb endings match their base word; phrases match as written.
    private static bool Mentions(string text, string word)
    {
        var normalized = string.Join(' ', Words(word));
        string[] forms =
        [
            normalized,
            normalized + "s",
            normalized + "es",
            normalized.EndsWith('e') ? normalized + "d" : normalized + "ed",
            normalized + "ing",
            normalized.EndsWith('e') ? normalized[..^1] + "ing" : normalized,
            normalized.EndsWith('y') ? normalized[..^1] + "ies" : normalized,
        ];
        return forms.Any(form => text.Contains(" " + form + " ", StringComparison.Ordinal));
    }

    private static string[] Split(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex WordPattern();
}
