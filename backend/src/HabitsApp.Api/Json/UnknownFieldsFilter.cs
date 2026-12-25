using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Options;

namespace HabitsApp.Api.Json;

// Checks every endpoint's JSON body for unknown fields: any field the body's type doesn't have is a 400 naming it,
// before the handler runs. The body was already read normally (where unknown fields are ignored), so this rereads
// it; Program.cs turns on buffering so it can.
public static class UnknownFieldsFilter
{
    public static EndpointFilterDelegate Create(EndpointFilterFactoryContext context, EndpointFilterDelegate next)
    {
        var body = context.MethodInfo.GetParameters()
            .FirstOrDefault(p => p.GetCustomAttributes().OfType<IFromBodyMetadata>().Any());
        if (body is null)
            return next;

        return async invocation =>
        {
            var http = invocation.HttpContext;
            var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
            http.Request.Body.Position = 0;
            using var json = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);

            var unknown = UnknownFields.Find(json.RootElement, body.ParameterType, options);
            if (unknown.Count > 0)
                return Results.ValidationProblem(unknown.Distinct().ToDictionary(path => path, _ => new[] { UnknownFields.Message }));

            return await next(invocation);
        };
    }
}
