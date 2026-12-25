using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace HabitsApp.Api.Json;

// Finds fields in incoming JSON that the target type doesn't have, so they're a 400 naming them instead of
// being silently ignored (decided Dec 25). Names match the way the serializer matches them (case-insensitively
// with the web defaults), and nested objects and lists are checked too.
public static class UnknownFields
{
    public const string Message = "Unknown field.";

    // The paths of the unknown fields, in the order found: "colour", "schedules[0].nmae", "options[1].label".
    public static List<string> Find(JsonElement json, Type type, JsonSerializerOptions options)
    {
        var found = new List<string>();
        Walk(json, options.GetTypeInfo(type), "", options, found);
        return found;
    }

    private static void Walk(JsonElement json, JsonTypeInfo type, string path, JsonSerializerOptions options, List<string> found)
    {
        if (type.Kind == JsonTypeInfoKind.Object && json.ValueKind == JsonValueKind.Object)
        {
            var comparison = options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var field in json.EnumerateObject())
            {
                var property = type.Properties.FirstOrDefault(p => string.Equals(p.Name, field.Name, comparison));
                if (property is null)
                    found.Add(Join(path, field.Name));
                else
                    Walk(field.Value, options.GetTypeInfo(property.PropertyType), Join(path, property.Name), options, found);
            }
        }
        else if (type.Kind == JsonTypeInfoKind.Enumerable && json.ValueKind == JsonValueKind.Array && type.ElementType is { } element)
        {
            var index = 0;
            foreach (var item in json.EnumerateArray())
                Walk(item, options.GetTypeInfo(element), $"{path}[{index++}]", options, found);
        }
        // Anything else (text, numbers, dates, raw JsonElement such as a habit's settings) has no fields to check here.
    }

    private static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";
}
