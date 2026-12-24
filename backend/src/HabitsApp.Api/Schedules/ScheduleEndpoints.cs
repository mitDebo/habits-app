namespace HabitsApp.Api.Schedules;

public static class ScheduleEndpoints
{
    // Slice 3 stub: the routes exist (so sign-in is still required) but do nothing yet.
    public static IEndpointRouteBuilder MapScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/schedules", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
        app.MapPut("/api/schedules", () => Results.StatusCode(StatusCodes.Status501NotImplemented));
        return app;
    }
}
