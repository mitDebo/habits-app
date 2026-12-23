namespace HabitsApp.Api.Habits;

// A habit's settings: one record per kind (a closed family). The kind itself travels next to
// the settings in the API ("kind": "toggle", "settings": { ... }) and has its own column.
public abstract record HabitSettings;

// Toggle: tapped to mark a day done. The mark is a check, or a cross ("crossed off", not "missed").
public sealed record ToggleSettings(string Mark = "✓") : HabitSettings;
