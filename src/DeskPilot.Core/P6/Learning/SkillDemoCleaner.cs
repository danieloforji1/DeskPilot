using DeskPilot.Core.P6.Skills;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Heuristic (no LLM) cleanup of teach demos: clipboard/backspace rewrite loops, raw coords,
/// and staging flags on otherwise allowlisted ops. Used before AI refine and as a heal fallback.
/// </summary>
public static class SkillDemoCleaner
{
    public sealed record CleanResult(SkillDefinition Skill, IReadOnlyList<string> Warnings, bool Changed);

    public static CleanResult Clean(SkillDefinition source)
    {
        var skill = Clone(source);
        skill.SchemaVersion = Models.P6Schema.Version;
        var warnings = new List<string>();
        var changed = false;

        // Clear untested_desktop on ops that are not staging-only — those flags block skill_run when
        // allowStagingSkillOps is off even for focus_window / observe_a11y / ui_type.
        foreach (var step in skill.Workflow)
        {
            var map = SkillOpMap.Get(step.Op);
            if (map == null) continue;
            if (!map.StagingOnly && step.UntestedDesktop)
            {
                step.UntestedDesktop = false;
                changed = true;
                warnings.Add($"Cleared untested_desktop on allowlisted op '{step.Op}' (step {step.Step}).");
            }
            if (map.StagingOnly)
                step.UntestedDesktop = true;
        }

        if (LooksLikeClipboardRewriteDemo(skill.Workflow))
        {
            skill.Workflow = BuildParameterizedEditWorkflow(skill, warnings);
            // Drop bogus keys_N inputs left by the deterministic compiler parameterizing ctrl+c demos.
            var before = skill.Inputs.Count;
            skill.Inputs.RemoveAll(i =>
                i.Name.StartsWith("keys_", StringComparison.OrdinalIgnoreCase) ||
                i.Name.StartsWith("text_", StringComparison.OrdinalIgnoreCase));
            if (skill.Inputs.Count != before)
                warnings.Add("Removed parameterized keystroke inputs from the clipboard demo.");
            changed = true;
            warnings.Add("Replaced clipboard/backspace rewrite demo with focus → observe → type {{new_name}} path.");
        }
        else
        {
            // Drop pure coordinate clicks with no element name (unusable under SafetyGuard staging off).
            var kept = new List<SkillStep>();
            foreach (var step in skill.Workflow.OrderBy(s => s.Step))
            {
                if (step.Op == "ui_click" && IsRawCoordOnly(step))
                {
                    changed = true;
                    warnings.Add($"Dropped raw-coordinate ui_click (step {step.Step}).");
                    continue;
                }
                kept.Add(step);
            }
            skill.Workflow = kept;
        }

        EnsureEditInputs(skill, warnings, ref changed);

        for (var i = 0; i < skill.Workflow.Count; i++)
            skill.Workflow[i].Step = i + 1;

        skill.KnownLimitations ??= new List<string>();
        skill.KnownLimitations.RemoveAll(l =>
            l.Contains("no LLM refine", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("Compiled deterministically", StringComparison.OrdinalIgnoreCase));
        if (changed && !skill.KnownLimitations.Any(l => l.Contains("demo cleaner", StringComparison.OrdinalIgnoreCase)))
            skill.KnownLimitations.Insert(0, "Heuristic demo cleaner applied — review {{inputs}} before production use");

        return new CleanResult(skill, warnings, changed);
    }

    private static bool LooksLikeClipboardRewriteDemo(IReadOnlyList<SkillStep> steps)
    {
        // Match both literal keys and compiler-parameterized keys ({{keys_N}}) via description text.
        static string Blob(SkillStep s)
        {
            var keys = s.Args.TryGetValue("keys", out var k) ? k ?? "" : "";
            return (s.Description + " " + keys).Trim().ToLowerInvariant();
        }

        var blobs = steps.Where(s => s.Op == "keyboard").Select(Blob).ToList();
        var hasCopy = blobs.Count(b => b.Contains("ctrl+c") || b.Contains("control+c") || b.Contains("ctrl\u002bc")) >= 1;
        var hasPaste = blobs.Count(b => b.Contains("ctrl+v") || b.Contains("control+v") || b.Contains("ctrl\u002bv")) >= 1;
        var hasBackspace = blobs.Count(b => b.Contains("backspace")) >= 2;
        var clicks = steps.Count(s => s.Op == "ui_click");
        return hasCopy && hasPaste && (hasBackspace || clicks >= 3);
    }

    private static bool IsRawCoordOnly(SkillStep step)
    {
        var hasElement = step.Args.TryGetValue("element", out var el) && !string.IsNullOrWhiteSpace(el);
        var hasName = step.Args.TryGetValue("name", out var n) && !string.IsNullOrWhiteSpace(n);
        var descHint = !string.IsNullOrWhiteSpace(step.Description) &&
                       (step.Description.Contains('\'') || step.Description.Contains('"'));
        var hasXY = step.Args.ContainsKey("x") || step.Args.ContainsKey("y");
        return hasXY && !hasElement && !hasName && !descHint;
    }

    private static List<SkillStep> BuildParameterizedEditWorkflow(SkillDefinition skill, List<string> warnings)
    {
        // Prefer element names seen in the demo as hints in descriptions only — values become inputs.
        var elementHint = skill.Workflow
            .Where(s => s.Op == "ui_click")
            .Select(s => s.Args.TryGetValue("element", out var e) ? e : null)
            .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

        warnings.Add(elementHint != null
            ? $"Demo targeted element hint '{Truncate(elementHint!, 60)}' — use inputs instead of hardcoded names."
            : "No element name in demo clicks; operator must focus the field before skill_run.");

        return new List<SkillStep>
        {
            new()
            {
                Step = 1,
                Op = "list_windows",
                Description = "List windows to locate the target app",
            },
            new()
            {
                Step = 2,
                Op = "focus_window",
                Description = "Focus target application window",
                Args = { ["title"] = "{{window_title}}" },
            },
            new()
            {
                Step = 3,
                Op = "observe_a11y",
                Description = "Observe UI; confirm the activity/field before editing",
                Args = { ["max"] = "80", ["filter"] = "{{activity_name}}" },
            },
            new()
            {
                Step = 4,
                Op = "keyboard",
                Description = "Select existing field text (ctrl+a) before typing the new value",
                Args = { ["keys"] = "ctrl+a" },
            },
            new()
            {
                Step = 5,
                Op = "ui_type",
                Description = "Type the new activity name (parameterized)",
                Args = { ["text"] = "{{new_name}}" },
            },
            new()
            {
                Step = 6,
                Op = "keyboard",
                Description = "Commit edit",
                Args = { ["keys"] = "enter" },
            },
            new()
            {
                Step = 7,
                Op = "report",
                Description = "Summarize rename outcome",
                Args = { ["message"] = "Updated activity '{{activity_name}}' → '{{new_name}}' (candidate — verify in P6)." },
            },
        };
    }

    private static void EnsureEditInputs(SkillDefinition skill, List<string> warnings, ref bool changed)
    {
        skill.Inputs ??= new List<SkillInput>();
        var added = false;
        foreach (var name in new[] { "window_title", "activity_name", "new_name" })
        {
            var joined = string.Join('\n', skill.Workflow.Select(s =>
                s.Description + " " + string.Join(' ', s.Args.Select(kv => kv.Key + "=" + kv.Value))));
            if (!joined.Contains("{{" + name + "}}", StringComparison.Ordinal))
                continue;
            if (skill.Inputs.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
                continue;
            skill.Inputs.Add(new SkillInput { Name = name, Type = "string", Required = true });
            added = true;
            warnings.Add($"Added required input '{name}'.");
        }

        if (skill.Aliases.Count == 0 && !string.IsNullOrWhiteSpace(skill.Purpose))
        {
            skill.Aliases.Add(skill.Purpose.Trim());
            added = true;
        }
        if (added) changed = true;
    }

    private static SkillDefinition Clone(SkillDefinition s) =>
        System.Text.Json.JsonSerializer.Deserialize<SkillDefinition>(
            System.Text.Json.JsonSerializer.Serialize(s))!;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
