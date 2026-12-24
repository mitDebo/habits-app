using System.Diagnostics;

namespace HabitsApp.Api.Outcomes;

public enum OutcomeStatus { Success, NotFound, Invalid, Conflict }

// What a service call came to: a value, or one of the ordinary ways it can fail. Exceptions are for bugs.
// A value converts to a success implicitly, so a service can just "return habit;".
public sealed class Outcome<T>
{
    private readonly T? _value;
    private readonly IReadOnlyDictionary<string, string[]>? _errors;

    private Outcome(OutcomeStatus status, T? value, IReadOnlyDictionary<string, string[]>? errors)
    {
        Status = status;
        _value = value;
        _errors = errors;
    }

    public OutcomeStatus Status { get; }

    public T Value => Status == OutcomeStatus.Success
        ? _value!
        : throw new InvalidOperationException($"A {Status} outcome has no value.");

    // Validation errors keyed by the field's path in the request ("name", "schedules[1].start").
    public IReadOnlyDictionary<string, string[]> Errors => Status == OutcomeStatus.Invalid
        ? _errors!
        : throw new InvalidOperationException($"A {Status} outcome has no errors.");

    public static Outcome<T> Success(T value) => new(OutcomeStatus.Success, value, null);
    public static Outcome<T> NotFound() => new(OutcomeStatus.NotFound, default, null);
    public static Outcome<T> Invalid(IReadOnlyDictionary<string, string[]> errors) => new(OutcomeStatus.Invalid, default, errors);
    public static Outcome<T> Conflict() => new(OutcomeStatus.Conflict, default, null);

    public static implicit operator Outcome<T>(T value) => Success(value);
}

public static class OutcomeHttpExtensions
{
    // The HTTP answer for an outcome: the given response on success; 404, a 400 validation problem
    // or 409 otherwise.
    public static IResult ToHttp<T>(this Outcome<T> outcome, Func<T, IResult> onSuccess) => outcome.Status switch
    {
        OutcomeStatus.Success => onSuccess(outcome.Value),
        OutcomeStatus.NotFound => Results.NotFound(),
        OutcomeStatus.Invalid => Results.ValidationProblem(outcome.Errors),
        OutcomeStatus.Conflict => Results.Conflict(),
        _ => throw new UnreachableException($"No HTTP answer for {outcome.Status}."),
    };
}
