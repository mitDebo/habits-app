namespace HabitsApp.Api.Recording;

// A recorded value: one record per habit kind (a closed family, like HabitSettings). The habit's kind decides which
// one a request is read as; stored as JSON in results.value, exactly as the API sends it.
public abstract record ResultValue;

// Toggle: tapped. Only ever true; an empty day already means "not toggled".
public sealed record ToggleValue(bool Toggled) : ResultValue;

// Number: a value inside the habit's range, on one of its steps.
public sealed record NumberValue(decimal Number) : ResultValue;

// Choice: one of the habit's options, by its emoji.
public sealed record ChoiceValue(string Emoji) : ResultValue;
