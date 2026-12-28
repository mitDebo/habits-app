using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.Habits;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Habits;

// Spec: v1-test-scenarios / slice 2 — create & list habits.
// Request:  { "name": "...", "kind": "toggle" | "number" | "choice", "settings": { ... } }
// Response: { "id", "kind", "name", "settings", "schedules" }; settings come back with defaults filled in
// and unset optional fields left out. The detailed settings rules are unit-tested in HabitRulesTests.
public class HabitEndpointsTests(HabitsApiFactory factory) : ApiTest(factory)
{
    private sealed record HabitBody(
        Guid Id,
        string Kind,
        string Name,
        JsonElement Settings,
        JsonElement Schedules
    );

    private const string Toggle = """{"name":"Read","kind":"toggle","settings":{"mark":"✗"}}""";

    private static Task<HttpResponseMessage> PostHabit(HttpClient client, string json) =>
        SendJson(client, HttpMethod.Post, "/api/habits", json);

    private static async Task<HabitBody> Created(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HabitBody>(Ct))!;
    }

    private static async Task<List<HabitBody>> ListHabits(HttpClient client)
    {
        var response = await client.GetAsync("/api/habits", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<HabitBody>>(Ct))!;
    }

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, actual),
            $"Expected {expected} but got {actual.GetRawText()}");

    // ---- POST /api/habits: toggle ----------------------------------------------------------

    [Fact]
    public async Task A_toggle_can_be_created_and_then_listed()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, Toggle));

        Assert.Equal("toggle", habit.Kind);
        Assert.Equal("Read", habit.Name);
        AssertJson("""{"mark":"✗"}""", habit.Settings);
        AssertJson("[]", habit.Schedules);
        var listed = Assert.Single(await ListHabits(client));
        Assert.Equal(habit.Id, listed.Id);
        Assert.Equal(habit.Name, listed.Name);
        AssertJson("""{"mark":"✗"}""", listed.Settings);
    }

    [Theory]
    [InlineData("""{"name":"Read","kind":"toggle"}""")]
    [InlineData("""{"name":"Read","kind":"toggle","settings":{}}""")]
    public async Task A_toggle_mark_defaults_to_a_check(string request)
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, request));

        AssertJson("""{"mark":"✓"}""", habit.Settings);
    }

    [Fact]
    public async Task The_name_is_trimmed()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, """{"name":"  Read  ","kind":"toggle"}"""));

        Assert.Equal("Read", habit.Name);
    }

    // A new habit is the first version of itself: its lasting identity (root) is its own id.
    [Fact]
    public async Task A_new_habit_is_stored_as_its_own_first_version()
    {
        var userId = Guid.NewGuid();
        var client = await NewUser(userId);

        var habit = await Created(await PostHabit(client, Toggle));

        await using var db = DatabaseFixture.CreateDbContext();
        var row = await db.Database.SqlQuery<HabitRow>($"""
            SELECT user_id AS "UserId", root_id AS "RootId", parent_id AS "ParentId", kind AS "Kind",
                   superseded_at AS "SupersededAt", deleted_at AS "DeletedAt"
            FROM habits.habits WHERE id = {habit.Id}
            """).SingleAsync(Ct);
        Assert.Equal(new HabitRow(userId, habit.Id, null, "toggle", null, null), row);
    }

    private sealed record HabitRow(
        Guid UserId,
        Guid RootId,
        Guid? ParentId,
        string Kind,
        DateTime? SupersededAt,
        DateTime? DeletedAt
    );

    [Fact]
    public async Task Duplicate_names_are_allowed()
    {
        var client = await NewUser();

        var first = await Created(await PostHabit(client, """{"name":"Read","kind":"toggle"}"""));
        var second = await Created(await PostHabit(client, """{"name":"Read","kind":"toggle"}"""));

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, (await ListHabits(client)).Count);
    }

    // A sample of each kind of mistake; HabitRulesTests covers every rule.
    [Theory]
    [InlineData("""{"name":"","kind":"toggle"}""", "name")]
    [InlineData("""{"name":"   ","kind":"toggle"}""", "name")]
    [InlineData("""{"kind":"toggle"}""", "name")]
    [InlineData("""{"name":"Sixteen chars!!!","kind":"toggle"}""", "name")]
    [InlineData("""{"name":"Read","kind":"streak"}""", "kind")]
    [InlineData("""{"name":"Read"}""", "kind")]
    [InlineData("""{"name":"Read","kind":"toggle","settings":{"mark":"x"}}""", "settings.mark")]
    public async Task An_invalid_toggle_is_400_naming_the_field_and_saves_nothing(string request, string field)
    {
        var client = await NewUser();

        var response = await PostHabit(client, request);

        await AssertValidationError(response, field);
        Assert.Empty(await ListHabits(client));
    }

    [Fact]
    public async Task Post_without_a_token_is_401()
    {
        var response = await PostHabit(Factory.CreateClient(), Toggle);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Post_before_the_profile_exists_is_404()
    {
        var client = UserWithoutProfile();

        var response = await PostHabit(client, Toggle);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- POST /api/habits: number ----------------------------------------------------------

    private const string Number =
        """{"name":"Pages","kind":"number","settings":{"unit":"pages","min":0,"max":50,"step":1,"displayType":"dial"}}""";

    [Fact]
    public async Task A_number_can_be_created_and_then_listed()
    {
        const string settings = """{"unit":"pages","min":0,"max":50,"step":1,"displayType":"dial"}""";
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, Number));

        Assert.Equal("number", habit.Kind);
        Assert.Equal("Pages", habit.Name);
        AssertJson(settings, habit.Settings);
        AssertJson("[]", habit.Schedules);
        var listed = Assert.Single(await ListHabits(client));
        Assert.Equal(habit.Id, listed.Id);
        Assert.Equal(habit.Name, listed.Name);
        AssertJson(settings, listed.Settings);
    }

    [Fact]
    public async Task A_number_shows_as_an_entry_by_default()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, """{"name":"Pages","kind":"number","settings":{"step":1}}"""));

        AssertJson("""{"step":1,"displayType":"entry"}""", habit.Settings);
    }

    [Fact]
    public async Task The_unit_is_trimmed_and_a_blank_unit_is_left_out()
    {
        var client = await NewUser();

        var trimmed = await Created(await PostHabit(client,
            """{"name":"Pages","kind":"number","settings":{"unit":"  pages ","step":1}}"""));
        var blank = await Created(await PostHabit(client,
            """{"name":"Laps","kind":"number","settings":{"unit":"  ","step":1}}"""));

        AssertJson("""{"unit":"pages","step":1,"displayType":"entry"}""", trimmed.Settings);
        AssertJson("""{"step":1,"displayType":"entry"}""", blank.Settings);
    }

    [Fact]
    public async Task Number_settings_keep_their_exact_decimals()
    {
        var client = await NewUser();

        await Created(await PostHabit(client,
            """{"name":"Dose","kind":"number","settings":{"min":0.5,"max":2.25,"step":0.00003}}"""));

        var listed = Assert.Single(await ListHabits(client));
        Assert.Equal(0.5m, listed.Settings.GetProperty("min").GetDecimal());
        Assert.Equal(2.25m, listed.Settings.GetProperty("max").GetDecimal());
        Assert.Equal(0.00003m, listed.Settings.GetProperty("step").GetDecimal());
    }

    // A sample of each kind of mistake; HabitRulesTests covers every rule.
    [Theory]
    [InlineData("""{"name":"Pages","kind":"number"}""", "settings")]                             // a number needs a step
    [InlineData("""{"name":"Pages","kind":"number","settings":{"step":0}}""", "settings.step")]
    [InlineData("""{"name":"Pages","kind":"number","settings":{"step":"lots"}}""", "settings")] // wrong type
    public async Task An_invalid_number_is_400_naming_the_field_and_saves_nothing(string request, string field)
    {
        var client = await NewUser();

        var response = await PostHabit(client, request);

        await AssertValidationError(response, field);
        Assert.Empty(await ListHabits(client));
    }

    // ---- POST /api/habits: choice ----------------------------------------------------------

    private const string Choice =
        """{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗","name":"Salad"},{"emoji":"🍔"}],"displayType":"wheel"}}""";

    [Fact]
    public async Task A_choice_can_be_created_and_then_listed()
    {
        const string settings = """{"options":[{"emoji":"🥗","name":"Salad"},{"emoji":"🍔"}],"displayType":"wheel"}""";
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, Choice));

        Assert.Equal("choice", habit.Kind);
        Assert.Equal("Lunch", habit.Name);
        AssertJson(settings, habit.Settings);
        AssertJson("[]", habit.Schedules);
        var listed = Assert.Single(await ListHabits(client));
        Assert.Equal(habit.Id, listed.Id);
        Assert.Equal(habit.Name, listed.Name);
        AssertJson(settings, listed.Settings);
    }

    [Fact]
    public async Task A_choice_shows_as_buttons_by_default()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client,
            """{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗"},{"emoji":"🍔"}]}}"""));

        AssertJson("""{"options":[{"emoji":"🥗"},{"emoji":"🍔"}],"displayType":"buttons"}""", habit.Settings);
    }

    [Fact]
    public async Task Option_names_are_trimmed_and_blank_ones_are_left_out()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client,
            """{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗","name":" Salad "},{"emoji":"🍔","name":"   "}]}}"""));

        AssertJson("""{"options":[{"emoji":"🥗","name":"Salad"},{"emoji":"🍔"}],"displayType":"buttons"}""", habit.Settings);
    }

    // A sample of each kind of mistake; HabitRulesTests covers every rule.
    [Theory]
    [InlineData("""{"name":"Lunch","kind":"choice"}""", "settings")]                              // a choice needs options
    [InlineData("""{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗"}]}}""", "settings.options")]
    [InlineData("""{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗"},{"emoji":"a"}]}}""",
        "settings.options[1].emoji")]
    public async Task An_invalid_choice_is_400_naming_the_field_and_saves_nothing(string request, string field)
    {
        var client = await NewUser();

        var response = await PostHabit(client, request);

        await AssertValidationError(response, field);
        Assert.Empty(await ListHabits(client));
    }

    // ---- unknown fields --------------------------------------------------------------------
    // A field the API doesn't know is a 400 naming it by its path, never silently ignored
    // (decided Dec 25, PR #41 phase 2). Known fields are still read in any letter case.

    [Theory]
    [InlineData("""{"name":"Read","kind":"toggle","colour":"red"}""", "colour")]
    [InlineData("""{"name":"Read","kind":"toggle","settings":{"mark":"✓","colour":"red"}}""", "settings.colour")]
    [InlineData("""{"name":"Pages","kind":"number","settings":{"step":1,"dispalyType":"slider"}}""", "settings.dispalyType")]
    [InlineData("""{"name":"Pages","kind":"number","settings":{"step":1,"show":"dial"}}""", "settings.show")]       // the old name
    [InlineData("""{"name":"Lunch","kind":"choice","settings":{"options":[{"emoji":"🥗","label":"Salad"},{"emoji":"🍔"}]}}""",
        "settings.options[0].label")]
    public async Task An_unknown_field_is_400_naming_it_and_saves_nothing(string request, string field)
    {
        var client = await NewUser();

        var response = await PostHabit(client, request);

        await AssertUnknownField(response, field);
        Assert.Empty(await ListHabits(client));
    }

    [Fact]
    public async Task Known_fields_are_accepted_in_any_letter_case()
    {
        var client = await NewUser();

        var habit = await Created(await PostHabit(client,
            """{"Name":"Pages","KIND":"number","Settings":{"Step":1,"DisplayType":"dial"}}"""));

        Assert.Equal(("Pages", "number"), (habit.Name, habit.Kind));
        AssertJson("""{"step":1,"displayType":"dial"}""", habit.Settings);
    }

    // ---- every kind ------------------------------------------------------------------------

    // One sample per kind, reusing the samples above. Every kind in HabitRules.Kinds needs an
    // entry, so a new kind can't arrive without a create test.
    private static readonly Dictionary<string, string> Samples = new()
    {
        ["toggle"] = Toggle,
        ["number"] = Number,
        ["choice"] = Choice,
    };

    public static TheoryData<string> Kinds => [.. HabitRules.Kinds];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Every_kind_can_be_created(string kind)
    {
        Assert.True(Samples.ContainsKey(kind), $"Add a sample for the \"{kind}\" kind.");
        var client = await NewUser();

        var habit = await Created(await PostHabit(client, Samples[kind]));

        Assert.Equal(kind, habit.Kind);
    }

    // ---- GET /api/habits -----------------------------------------------------------------

    [Fact]
    public async Task A_new_user_has_no_habits()
    {
        var client = await NewUser();

        Assert.Empty(await ListHabits(client));
    }

    [Fact]
    public async Task Habits_are_listed_oldest_first()
    {
        Factory.Clock.Set(new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero));
        var client = await NewUser();
        foreach (var name in new[] { "First", "Second", "Third" })
        {
            await Created(await PostHabit(client, $$"""{"name":"{{name}}","kind":"toggle"}"""));
            Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var names = (await ListHabits(client)).Select(h => h.Name);

        Assert.Equal(["First", "Second", "Third"], names);
    }

    [Fact]
    public async Task Other_users_habits_never_appear()
    {
        var alice = await NewUser();
        var bob = await NewUser();
        var aliceHabit = await Created(await PostHabit(alice, """{"name":"Alice's","kind":"toggle"}"""));

        var bobHabit = await Created(await PostHabit(bob, """{"name":"Bob's","kind":"toggle"}"""));

        // Assert.Equal compares whole sequences: exactly these ids, nothing extra.
        Assert.NotEqual(aliceHabit.Id, bobHabit.Id);
        Assert.Equal([aliceHabit.Id], (await ListHabits(alice)).Select(h => h.Id));
        Assert.Equal([bobHabit.Id], (await ListHabits(bob)).Select(h => h.Id));
    }

    // Versions and deletes arrive in slices 6 and 7; here the rows are marked by hand.
    [Theory]
    [InlineData("superseded_at")]
    [InlineData("deleted_at")]
    public async Task Only_current_undeleted_versions_are_listed(string column)
    {
        var client = await NewUser();
        var kept = await Created(await PostHabit(client, """{"name":"Kept","kind":"toggle"}"""));
        var hidden = await Created(await PostHabit(client, """{"name":"Hidden","kind":"toggle"}"""));

        await using var db = DatabaseFixture.CreateDbContext();
        var id = hidden.Id;
        await (column switch
        {
            "superseded_at" => db.Database.ExecuteSqlAsync(
                $"UPDATE habits.habits SET superseded_at = now() WHERE id = {id}", Ct),
            "deleted_at" => db.Database.ExecuteSqlAsync(
                $"UPDATE habits.habits SET deleted_at = now() WHERE id = {id}", Ct),
            _ => throw new ArgumentOutOfRangeException(nameof(column)),
        });

        Assert.Equal([kept.Id], (await ListHabits(client)).Select(h => h.Id));
    }

    [Fact]
    public async Task Get_without_a_token_is_401()
    {
        var response = await Factory.CreateClient().GetAsync("/api/habits", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- GET /api/habits/{habitId} ---------------------------------------------------------
    // Root id in the URL. Added Dec 24 (walkthrough-edits PR #41, phase 2).

    private static Task<HttpResponseMessage> GetHabit(HttpClient client, Guid habitId) =>
        client.GetAsync($"/api/habits/{habitId}", Ct);

    [Fact]
    public async Task A_habit_can_be_read_by_its_id()
    {
        var client = await NewUser();
        var created = await Created(await PostHabit(client, Toggle));

        var response = await GetHabit(client, created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var habit = (await response.Content.ReadFromJsonAsync<HabitBody>(Ct))!;
        Assert.Equal(created.Id, habit.Id);
        Assert.Equal("toggle", habit.Kind);
        Assert.Equal("Read", habit.Name);
        AssertJson("""{"mark":"✗"}""", habit.Settings);
        AssertJson("[]", habit.Schedules);
    }

    [Fact]
    public async Task The_location_from_create_leads_to_the_habit()
    {
        var client = await NewUser();
        var response = await PostHabit(client, Toggle);
        var created = await Created(response);

        var location = response.Headers.Location;

        Assert.NotNull(location);
        var fetched = await client.GetAsync(location, Ct);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.Equal(created.Id, (await fetched.Content.ReadFromJsonAsync<HabitBody>(Ct))!.Id);
    }

    [Fact]
    public async Task An_unknown_habit_is_404()
    {
        var client = await NewUser();

        var response = await GetHabit(client, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // 404, never 403: another user's habit must look exactly like one that doesn't exist.
    [Fact]
    public async Task Another_users_habit_is_404()
    {
        var alice = await NewUser();
        var bob = await NewUser();
        var alicesHabit = await Created(await PostHabit(alice, Toggle));

        var response = await GetHabit(bob, alicesHabit.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Deletes arrive in slice 7; here the row is marked by hand.
    [Fact]
    public async Task A_deleted_habit_is_404()
    {
        var client = await NewUser();
        var habit = await Created(await PostHabit(client, Toggle));
        await using var db = DatabaseFixture.CreateDbContext();
        var id = habit.Id;
        await db.Database.ExecuteSqlAsync($"UPDATE habits.habits SET deleted_at = now() WHERE id = {id}", Ct);

        var response = await GetHabit(client, habit.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_one_without_a_token_is_401()
    {
        var owner = await NewUser();
        var habit = await Created(await PostHabit(owner, Toggle));

        var response = await GetHabit(Factory.CreateClient(), habit.Id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
