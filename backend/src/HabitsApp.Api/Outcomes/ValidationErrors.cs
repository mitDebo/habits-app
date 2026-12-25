namespace HabitsApp.Api.Outcomes;

// Validation results, shared by every rules class: field name → messages. Empty means valid.
public static class ValidationErrors
{
    // The answer when everything is valid. One shared instance; read-only, so nobody can add to it.
    public static IReadOnlyDictionary<string, string[]> None { get; } = new Dictionary<string, string[]>();

    // A single error on one field.
    public static IReadOnlyDictionary<string, string[]> For(string field, string message) =>
        new Dictionary<string, string[]> { [field] = [message] };
}
