using System.Text.RegularExpressions;

namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Deterministic task → skill routing (exact alias, then keyword/metadata).
/// Does not call an LLM. Never invents project/activity ids.
/// </summary>
public sealed class TaskRouter
{
    public sealed record RouteResult(
        bool Matched,
        SkillDefinition? Skill,
        double Confidence,
        string Strategy,
        IReadOnlyList<string> Evidence,
        string? FallbackReason,
        IReadOnlyDictionary<string, string?> ExtractedInputs);

    public RouteResult Route(string userMessage, IEnumerable<SkillDefinition> skills)
    {
        var text = (userMessage ?? "").Trim();
        if (text.Length == 0)
            return new RouteResult(false, null, 0, "empty", Array.Empty<string>(), "empty message", EmptyInputs());

        var list = skills.Where(s => s.Status is not ("suspended" or "deprecated")).ToList();
        if (list.Count == 0)
            return new RouteResult(false, null, 0, "none", Array.Empty<string>(), "no skills registered", EmptyInputs());

        // 1) Exact alias match (case-insensitive, trimmed).
        foreach (var skill in list)
        {
            foreach (var alias in skill.Aliases ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(alias)) continue;
                if (string.Equals(text, alias.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    var inputs = ExtractInputs(text, skill);
                    return new RouteResult(true, skill, 1.0, "exact_alias",
                        new[] { $"alias:{alias}" }, null, inputs);
                }
            }
        }

        // 2) Alias is a prefix / "please X" soft match.
        foreach (var skill in list)
        {
            foreach (var alias in skill.Aliases ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(alias)) continue;
                var a = alias.Trim();
                if (text.StartsWith(a, StringComparison.OrdinalIgnoreCase) ||
                    text.EndsWith(a, StringComparison.OrdinalIgnoreCase) ||
                    ContainsPhrase(text, a))
                {
                    var inputs = ExtractInputs(text, skill);
                    return new RouteResult(true, skill, 0.85, "alias_phrase",
                        new[] { $"alias_phrase:{a}" }, null, inputs);
                }
            }
        }

        // 3) Keyword / metadata overlap on name + purpose + aliases.
        RouteResult? best = null;
        foreach (var skill in list)
        {
            var tokens = Tokenize(string.Join(' ', new[] { skill.Name, skill.Purpose }.Concat(skill.Aliases ?? Enumerable.Empty<string>())));
            var msgTokens = Tokenize(text);
            if (tokens.Count == 0 || msgTokens.Count == 0) continue;
            var overlap = tokens.Intersect(msgTokens, StringComparer.OrdinalIgnoreCase).ToList();
            if (overlap.Count == 0) continue;
            var confidence = Math.Min(0.75, 0.25 + (0.1 * overlap.Count));
            if (best == null || confidence > best.Confidence)
            {
                best = new RouteResult(true, skill, confidence, "keyword",
                    overlap.Select(o => "kw:" + o).ToList(), null, ExtractInputs(text, skill));
            }
        }

        if (best != null && best.Confidence >= 0.45)
            return best;

        return new RouteResult(false, null, best?.Confidence ?? 0, "unmatched",
            best?.Evidence ?? Array.Empty<string>(),
            "No unambiguous skill match; use discovery mode / LLM.",
            EmptyInputs());
    }

    /// <summary>
    /// Conservative NL param extraction: quoted strings and simple "title X" / "window X" patterns.
    /// Never invents activity/project ids.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ExtractInputs(string message, SkillDefinition skill)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var input in skill.Inputs)
            result[input.Name] = null;

        var quoted = Regex.Matches(message, "\"([^\"]+)\"|'([^']+)'");
        string? firstQuoted = quoted.Count > 0
            ? (quoted[0].Groups[1].Success ? quoted[0].Groups[1].Value : quoted[0].Groups[2].Value)
            : null;

        foreach (var input in skill.Inputs)
        {
            if (string.Equals(input.Name, "title", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(input.Name, "window_title", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(message, @"(?:title|window)\s+[""']?(.+?)[""']?$", RegexOptions.IgnoreCase);
                if (m.Success) result[input.Name] = m.Groups[1].Value.Trim();
                else if (firstQuoted != null) result[input.Name] = firstQuoted;
            }
            else if (string.Equals(input.Name, "filter", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(message, @"filter\s+[""']?(.+?)[""']?$", RegexOptions.IgnoreCase);
                if (m.Success) result[input.Name] = m.Groups[1].Value.Trim();
                else if (firstQuoted != null) result[input.Name] = firstQuoted;
            }
            else if (string.Equals(input.Name, "seconds", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(message, @"(\d+(?:\.\d+)?)\s*seconds?", RegexOptions.IgnoreCase);
                if (m.Success) result[input.Name] = m.Groups[1].Value;
            }
            else if (firstQuoted != null && result[input.Name] == null && input.Required)
            {
                // Only assign quoted text to a required generic string when nothing else matched.
                if (input.Type is "string" or "enum") result[input.Name] = firstQuoted;
            }
        }

        return result;
    }

    private static bool ContainsPhrase(string text, string phrase) =>
        text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0;

    private static HashSet<string> Tokenize(string text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text.ToLowerInvariant(), "[a-z0-9_]{3,}"))
            set.Add(m.Value);
        set.Remove("the");
        set.Remove("and");
        set.Remove("for");
        set.Remove("with");
        return set;
    }

    private static IReadOnlyDictionary<string, string?> EmptyInputs() =>
        new Dictionary<string, string?>();
}
