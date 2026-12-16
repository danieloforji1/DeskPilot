using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.P6.Skills;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Compiles candidate skills from successful executions or teach captures.
/// Deterministic (no LLM): drops failed tool noise, undoes, duplicate clicks, and merges typing.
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
                var args = new Dictionary<string, string?>(t.Args, StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(t.ElementName) &&
                    !args.ContainsKey("element") &&
                    !args.ContainsKey("name"))
                    args["element"] = t.ElementName;
                rawSteps.Add((t.Op, t.Description, args, map.StagingOnly || t.UntestedDesktop));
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

        // Deterministic cleanup — not AI. Undo pairs, duplicate clicks, merge typing, drop screenshot noise.
        var compact = RefineSteps(rawSteps, warnings);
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

        var cleaned = SkillDemoCleaner.Clean(skill);
        skill = cleaned.Skill;
        warnings.AddRange(cleaned.Warnings);

        var validation = SkillValidator.Validate(skill).ToList();
        if (validation.Count > 0)
            return new CompileResult(false, skill, warnings, validation);

        warnings.Add("Compiled as candidate. Prefer AI refine/heal for reusable {{inputs}}; do not auto-verify.");
        return new CompileResult(true, skill, warnings, Array.Empty<string>());
    }

    /// <summary>
    /// Heuristic teach/experience cleanup (no model). Order matters.
    /// </summary>
    private static List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)> RefineSteps(
        List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)> steps,
        List<string> warnings)
    {
        var work = steps.ToList();

        // 1) Undo pairs: keyboard ctrl+z / ctrl+y removes itself and the previous mutating step.
        for (var i = 0; i < work.Count; i++)
        {
            if (work[i].Op != "keyboard") continue;
            var keys = (work[i].Args.TryGetValue("keys", out var k) ? k : null)?.Trim().ToLowerInvariant() ?? "";
            if (keys is not ("ctrl+z" or "ctrl+shift+z" or "ctrl+y")) continue;
            var removeAt = i;
            var removePrev = -1;
            for (var j = i - 1; j >= 0; j--)
            {
                if (work[j].Op is "ui_click" or "ui_type" or "keyboard" or "drag" or "launch" or "set_clipboard" or "apply")
                {
                    removePrev = j;
                    break;
                }
            }
            warnings.Add(removePrev >= 0
                ? $"Dropped undo ({keys}) and preceding '{work[removePrev].Op}' (demo correction)."
                : $"Dropped orphan undo ({keys}).");
            work.RemoveAt(removeAt);
            if (removePrev >= 0)
            {
                work.RemoveAt(removePrev);
                i = Math.Max(-1, removePrev - 1);
            }
            else i--;
        }

        // 2) Backspace after type: trim previous ui_type instead of keeping a backspace key step.
        for (var i = 0; i < work.Count; i++)
        {
            if (work[i].Op != "keyboard") continue;
            var keys = (work[i].Args.TryGetValue("keys", out var k) ? k : null)?.Trim().ToLowerInvariant() ?? "";
            if (keys != "backspace") continue;
            var prev = i > 0 ? work[i - 1] : default;
            if (prev.Op == "ui_type" && prev.Args.TryGetValue("text", out var text) && !string.IsNullOrEmpty(text))
            {
                var trimmed = text!.Length <= 1 ? "" : text[..^1];
                if (trimmed.Length == 0)
                {
                    warnings.Add("Dropped ui_type emptied by backspace.");
                    work.RemoveAt(i);
                    work.RemoveAt(i - 1);
                    i = Math.Max(-1, i - 2);
                }
                else
                {
                    prev.Args["text"] = trimmed;
                    prev.Description = $"type '{Truncate(trimmed, 40)}'";
                    work[i - 1] = prev;
                    warnings.Add("Applied backspace to preceding ui_type (dropped backspace step).");
                    work.RemoveAt(i);
                    i--;
                }
            }
        }

        // 3) Merge consecutive ui_type into one string.
        for (var i = 1; i < work.Count; i++)
        {
            if (work[i].Op != "ui_type" || work[i - 1].Op != "ui_type") continue;
            var a = work[i - 1].Args.TryGetValue("text", out var t0) ? t0 ?? "" : "";
            var b = work[i].Args.TryGetValue("text", out var t1) ? t1 ?? "" : "";
            var merged = a + b;
            work[i - 1].Args["text"] = merged;
            work[i - 1] = work[i - 1] with { Description = $"type '{Truncate(merged, 40)}'" };
            warnings.Add("Merged consecutive ui_type steps.");
            work.RemoveAt(i);
            i--;
        }

        // 4) Drop consecutive duplicate clicks (same element or same x,y).
        for (var i = 1; i < work.Count; i++)
        {
            if (work[i].Op != "ui_click" || work[i - 1].Op != "ui_click") continue;
            if (SameClick(work[i - 1].Args, work[i].Args))
            {
                warnings.Add("Dropped duplicate consecutive ui_click.");
                work.RemoveAt(i);
                i--;
            }
        }

        // 5) Drop consecutive duplicate screenshots / wait-zero noise.
        var result = new List<(string Op, string Description, Dictionary<string, string?> Args, bool Staging)>();
        string? lastOp = null;
        foreach (var step in work)
        {
            if ((step.Op is "screenshot_full" or "screenshot_crop" or "move_mouse") && lastOp == step.Op)
            {
                warnings.Add($"Dropped duplicate consecutive {step.Op}.");
                continue;
            }
            if (step.Op == "wait")
            {
                var sec = step.Args.TryGetValue("seconds", out var s) ? s : null;
                if (sec is "0" or "0.0" or null)
                {
                    warnings.Add("Dropped empty wait.");
                    continue;
                }
            }
            result.Add(step);
            lastOp = step.Op;
        }

        return result;
    }

    private static bool SameClick(Dictionary<string, string?> a, Dictionary<string, string?> b)
    {
        if (a.TryGetValue("element", out var ea) && b.TryGetValue("element", out var eb)
            && !string.IsNullOrWhiteSpace(ea) && string.Equals(ea, eb, StringComparison.OrdinalIgnoreCase))
            return true;
        var ax = a.TryGetValue("x", out var x0) ? x0 : null;
        var ay = a.TryGetValue("y", out var y0) ? y0 : null;
        var bx = b.TryGetValue("x", out var x1) ? x1 : null;
        var by = b.TryGetValue("y", out var y1) ? y1 : null;
        return ax != null && ay != null && ax == bx && ay == by;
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
