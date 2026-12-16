using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskPilot.Core.P6.Skills;

/// <summary>Substitutes {{input}} templates into skill step args and builds tool JSON.</summary>
public static partial class SkillParameterBinder
{
    public static string Substitute(string? template, IReadOnlyDictionary<string, string?> inputs)
    {
        if (string.IsNullOrEmpty(template)) return template ?? "";
        return TemplateRegex().Replace(template, m =>
        {
            var key = m.Groups[1].Value;
            if (inputs.TryGetValue(key, out var value) && value != null) return value;
            return m.Value; // leave unresolved for validation to catch
        });
    }

    public static IReadOnlyList<string> FindUnresolved(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
        return TemplateRegex().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();
    }

    public static Dictionary<string, string?> BindArgs(Dictionary<string, string?>? args, IReadOnlyDictionary<string, string?> inputs)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (args == null) return result;
        foreach (var (k, v) in args)
            result[k] = Substitute(v, inputs);
        return result;
    }

    public static JsonElement ToToolArguments(IReadOnlyDictionary<string, string?> boundArgs)
    {
        var obj = new JsonObject();
        foreach (var (key, raw) in boundArgs)
        {
            if (raw == null) continue;
            // Skip runner-local keys that are not DeskPilot tool parameters.
            if (key is "contains" or "timeout_seconds" or "poll_seconds" or "observe_op" or "tool")
                continue;
            obj[key] = Coerce(raw);
        }
        return JsonSerializer.SerializeToElement(obj);
    }

    public static JsonNode Coerce(string raw)
    {
        if (bool.TryParse(raw, out var b)) return b;
        if (int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i))
            return i;
        if (double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
            return d;
        return raw;
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex TemplateRegex();
}
