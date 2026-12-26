using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HabitsApp.Api.Json;

// The JSON options for the values we store as JSON and read back strictly: a habit's settings and a recorded value.
// Strict on the way in (a missing step, a null emoji or "step": "lots" is an error, not a silent default); unset
// optional fields are left out on the way out. Web defaults otherwise (camelCase, names matched in any letter case).
public static class StrictJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
