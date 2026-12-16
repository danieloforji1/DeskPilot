using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.P6.Skills;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Compiles candidate skills from successful executions or teach captures.
/// Never auto-verifies. Never sets <c>allows_bulk</c>. Prefers stable observe ops over raw clicks.
/// </summary>
public sealed class SkillCompiler
{
    public sealed record CompileRequest(
        string Purpose,
        string? Name = null,
        string Application = "other",
        IReadOnlyList<ExperienceToolCall>? ToolCalls = null,
        IReadOnlyList<Teach.TeachStep>? TeachSteps = null,
        string? ProvenanceExperienceId = null,
        IReadOnlyList<string>? Aliases = null);

    public sealed record CompileResult(
        bool Ok,
        SkillDefinition? Skill,
        IReadOnlyList<string> Warnings,
        IReadOnlyList<string> Errors);

    private static readonly Dictionary<string, string> ToolToOp = new(StringComparer.Ordinal)
    {
        ["list_windows"] = "list_windows",
        ["focus_window"] = "focus_window",
        ["ui_elements"] = "observe_a11y",
        ["screenshot"] = "screenshot_full",
        ["zoom"] = "screenshot_crop",
        ["press_keys"] = "keyboard",
        ["type_text"] = "ui_type",
        ["wait"] = "wait",
        ["scroll"] = "scroll",
        ["move_mouse"] = "move_mouse",
        ["get_clipboard"] = "get_clipboard",
        ["set_clipboard"] = "set_clipboard",
        ["vault_read"] = "vault_read",
        ["click"] = "ui_click",
        ["drag"] = "drag",
        ["launch"] = "launch",
    };

    public CompileResult Compile(CompileRequest request)
    {
        var warnings = new List<string>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Purpose))
            return new CompileResult(false, null, warnings, new[] { "purpose required" });

        var rawSteps = new List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)>();

        if (request.TeachSteps is { Count: > 0 })
        {
            foreach (var t in request.TeachSteps.Where(s => !s.Removed).OrderBy(s => s.Index))
            {
                if (string.IsNullOrWhiteSpace(t.Op)) continue;
                if (!SkillOpMap.IsKnownOp(t.Op))
                {
                    warnings.Add($"Skipped unknown teach op '{t.Op}'.");
                    continue;
                }
                var map = SkillOpMap.Get(t.Op)!;
                rawSteps.Add((t.Op, t.Description, new Dictionary<string, string?>(t.Args, StringComparer.Ordinal), map.StagingOnly || t.UntestedDesktop));
            }
        }
        else if (request.ToolCalls is { Count: > 0 })
        {
            foreach (var call in request.ToolCalls)
            {
                if (call.Result is "fail" or "blocked") continue; // drop failed noise
                if (call.Name.StartsWith("skill_", StringComparison.Ordinal)) continue;
                if (!ToolToOp.TryGetValue(call.Name, out var op))
                {
                    warnings.Add($"Skipped unmapped tool '{call.Name}'.");
                    continue;
                }
                var map = SkillOpMap.Get(op)!;
                var args = ParseNotesAsArgs(call.Notes);
                rawSteps.Add((op, $"{call.Name}: {ExperienceSanitizer.SanitizeNotes(call.Notes, 80)}", args, map.StagingOnly));
            }
        }
        else
        {
            return new CompileResult(false, null, warnings, new[] { "no tool calls or teach steps to compile" });
        }

        // Remove consecutive duplicate observe/screenshot noise.
        var compact = CompactNoise(rawSteps, warnings);
        // Prefer observe_a11y over a following ui_click when both present in a pair (keep both but mark click staging).
        for (var i = 0; i < compact.Count; i++)
        {
            if (compact[i].Op == "ui_click")
            {
                compact[i] = compact[i] with { Staging = true };
                warnings.Add($"Step {i + 1}: ui_click kept as staging/untested_desktop (prefer a11y targets).");
            }
        }

        if (compact.Count == 0)
            return new CompileResult(false, null, warnings, new[] { "nothing left after noise removal" });

        var inputs = new List<SkillInput>();
        var workflow = new List<SkillStep>();
        var paramIndex = 0;
        for (var i = 0; i < compact.Count; i++)
        {
            var step = compact[i];
            var args = new Dictionary<string, string?>(step.Args, StringComparer.Ordinal);
            // Parameterize obvious string literals (titles, typed text) — not coordinates as production params.
            foreach (var key in args.Keys.ToList())
            {
                var val = args[key];
                if (string.IsNullOrWhiteSpace(val)) continue;
                if (key is "x" or "y" or "from_x" or "from_y" or "to_x" or "to_y" or "width" or "height")
                    continue; // leave coords literal; staging click already flagged
                if (key is "title" or "text" or "window_title" or "filter" or "target" or "keys")
                {
                    paramIndex++;
                    var name = SanitizeInputName(key, paramIndex);
                    if (inputs.All(inp => inp.Name != name))
                        inputs.Add(new SkillInput { Name = name, Type = "string", Required = true });
                    args[key] = "{{" + name + "}}";
                }
            }

            workflow.Add(new SkillStep
            {
                Step = i + 1,
                Op = step.Op,
                Description = string.IsNullOrWhiteSpace(step.Description) ? step.Op : step.Description,
                Args = args,
                UntestedDesktop = step.Staging,
                OnFailure = "abort",
            });
        }

        // Trailing report for readability.
        workflow.Add(new SkillStep
        {
            Step = workflow.Count + 1,
            Op = "report",
            Description = "Summarize compiled skill outcome",
            Args = { ["message"] = "Compiled candidate skill finished." },
        });

        var slug = Slug(request.Name ?? request.Purpose);
        var skill = new SkillDefinition
        {
            SkillId = "skill.candidate." + slug + "." + ShortHash(request.Purpose + string.Join('|', workflow.Select(w => w.Op))),
            Name = string.IsNullOrWhiteSpace(request.Name) ? Truncate(request.Purpose, 60) : request.Name!.Trim(),
            Purpose = ExperienceSanitizer.SanitizeIntent(request.Purpose, 400),
            Aliases = (request.Aliases ?? Array.Empty<string>()).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList(),
            Application = string.IsNullOrWhiteSpace(request.Application) ? "other" : request.Application,
            Status = "candidate",
            RiskLevel = workflow.Any(w => w.Op is "ui_type" or "ui_click" or "keyboard" or "launch" or "apply") ? "medium" : "read",
            Version = "0.1.0",
            Inputs = inputs,
            Preconditions = { "Compiled from experience/teach; validate in staging before production" },
            Postconditions = { "Candidate workflow completed or aborted on failure" },
            Verification = { "Human review required — compiler does not auto-verify" },
            KnownLimitations =
            {
                "Candidate only — not production_eligible",
                "Do not generalize single-target edits to unrestricted bulk",
                request.ProvenanceExperienceId != null ? "provenance:" + request.ProvenanceExperienceId : "provenance:teach_or_tools",
            },
            Workflow = workflow,
            MutatesSchedule = false,
            AllowsBulk = false, // never auto-generalize to bulk
            Stats = new SkillStats(),
        };

        var validation = SkillValidator.Validate(skill).ToList();
        if (validation.Count > 0)
            return new CompileResult(false, skill, warnings, validation);

        warnings.Add("Compiled as candidate. Do not auto-verify; test in a controlled environment.");
        return new CompileResult(true, skill, warnings, Array.Empty<string>());
    }

    private static List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)> CompactNoise(
        List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)> steps,
        List<string> warnings)
    {
        var result = new List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)>();
        string? lastOp = null;
        foreach (var step in steps)
        {
            if (step.Op is "screenshot_full" or "screenshot_crop" && lastOp == step.Op)
            {
                warnings.Add($"Dropped duplicate consecutive {step.Op}.");
                continue;
            }
            result.Add(step);
            lastOp = step.Op;
        }
        return result;
    }

    private static Dictionary<string, string?> ParseNotesAsArgs(string? notes)
    {
        // Tool notes are sanitized prose; we only recover simple key patterns when present.
        var args = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(notes)) return args;
        var title = Regex.Match(notes, @"title[""']?\s*[:=]\s*[""']?([^""'\]]+)", RegexOptions.IgnoreCase);
        if (title.Success) args["title"] = title.Groups[1].Value.Trim();
        var text = Regex.Match(notes, @"Type\s+[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        if (text.Success) args["text"] = text.Groups[1].Value;
        var keys = Regex.Match(notes, @"Press\s+(\S+)", RegexOptions.IgnoreCase);
        if (keys.Success) args["keys"] = keys.Groups[1].Value;
        return args;
    }

    private static string SanitizeInputName(string key, int index)
    {
        var baseName = Regex.Replace(key, @"[^a-zA-Z0-9_]", "_");
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "param";
        return baseName + "_" + index;
    }

    private static string Slug(string text)
    {
        var s = Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
        if (s.Length > 40) s = s[..40].Trim('_');
        return string.IsNullOrEmpty(s) ? "skill" : s;
    }

    private static string ShortHash(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].Trim() + "…";
}
