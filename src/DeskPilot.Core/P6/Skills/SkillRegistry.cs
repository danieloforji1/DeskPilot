using System.Text.Json;
using System.Text.Json.Serialization;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Persistent local registry of declarative skills (one JSON file per skill).
/// No arbitrary code execution — definitions are schema-validated allowlisted ops only.
/// </summary>
public sealed class SkillRegistry
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _root;
    private readonly object _gate = new();
    private Dictionary<string, SkillDefinition> _skills = new(StringComparer.OrdinalIgnoreCase);

    public SkillRegistry(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _root = Path.GetFullPath(rootDirectory);
    }

    public string Root => _root;

    public static string DefaultPath() => Path.Combine(AppPaths.LocalRoot, "skills");

    public static string ResolvePath(P6AgentSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.SkillRegistryPath))
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.SkillRegistryPath.Trim().Trim('"')));
        return DefaultPath();
    }

    public void EnsureCreated(bool seedBuiltIns = true)
    {
        Directory.CreateDirectory(_root);
        Reload();
        if (seedBuiltIns)
            SeedBuiltInsIfMissing();
    }

    public void Reload()
    {
        var map = new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*.skill.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var skill = JsonSerializer.Deserialize<SkillDefinition>(json, JsonOptions);
                    if (skill == null || string.IsNullOrWhiteSpace(skill.SkillId)) continue;
                    var errors = SkillValidator.Validate(skill);
                    if (errors.Count > 0) continue; // skip invalid files rather than crashing
                    map[skill.SkillId] = skill;
                }
                catch (Exception)
                {
                    // ignore corrupt files
                }
            }
        }
        lock (_gate) _skills = map;
    }

    public IReadOnlyList<SkillDefinition> List()
    {
        lock (_gate) return _skills.Values.OrderBy(s => s.SkillId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public SkillDefinition? Get(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)) return null;
        lock (_gate) return _skills.TryGetValue(skillId.Trim(), out var s) ? s : null;
    }

    public void Upsert(SkillDefinition skill)
    {
        SkillValidator.ValidateOrThrow(skill);
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, SanitizeFileName(skill.SkillId) + ".skill.json");
        var json = JsonSerializer.Serialize(skill, JsonOptions);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
        lock (_gate) _skills[skill.SkillId] = skill;
    }

    public bool Remove(string skillId)
    {
        var path = Path.Combine(_root, SanitizeFileName(skillId) + ".skill.json");
        lock (_gate) _skills.Remove(skillId);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public void SeedBuiltInsIfMissing()
    {
        foreach (var skill in BuiltInSkills.All.Concat(P6StagingSkills.All))
        {
            if (Get(skill.SkillId) == null)
                Upsert(Clone(skill));
        }
    }

    private static SkillDefinition Clone(SkillDefinition s) =>
        JsonSerializer.Deserialize<SkillDefinition>(JsonSerializer.Serialize(s, JsonOptions), JsonOptions)!;

    private static string SanitizeFileName(string skillId)
    {
        var name = skillId.Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}

/// <summary>Generic desktop primitives shipped as verified/candidate seeds (no P6 UI invention).</summary>
public static class BuiltInSkills
{
    public static IReadOnlyList<SkillDefinition> All { get; } = new[]
    {
        new SkillDefinition
        {
            SkillId = "skill.desktop.list_windows",
            Name = "List windows",
            Purpose = "List open top-level windows via the Bloqz Pilot list_windows tool.",
            Aliases = { "list windows", "show windows", "what windows are open" },
            Application = "other",
            Status = "verified",
            RiskLevel = "read",
            Version = "1.0.0",
            Inputs = { },
            Preconditions = { "Bloqz Pilot computer tools available" },
            Postconditions = { "Window list returned" },
            Verification = { "tool result is non-empty text" },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "list_windows",
                    Description = "List open windows",
                },
                new SkillStep
                {
                    Step = 2,
                    Op = "report",
                    Description = "Report window list to the user",
                    Args = { ["message"] = "Open windows:" },
                },
            },
        },
        new SkillDefinition
        {
            SkillId = "skill.desktop.focus_window",
            Name = "Focus window",
            Purpose = "Bring a window to the front by title or process name.",
            Aliases = { "focus window", "switch to window", "activate window" },
            Application = "other",
            Status = "verified",
            RiskLevel = "low",
            Version = "1.0.0",
            Inputs =
            {
                new SkillInput { Name = "title", Type = "string", Required = true },
            },
            Preconditions = { "Target window exists" },
            Postconditions = { "Window focused or tool error returned" },
            Verification = { "focus_window tool completed" },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "focus_window",
                    Description = "Focus the requested window",
                    Args = { ["title"] = "{{title}}" },
                },
            },
        },
        new SkillDefinition
        {
            SkillId = "skill.desktop.wait_settle",
            Name = "Wait for UI settle",
            Purpose = "Wait a bounded number of seconds for the UI to settle.",
            Aliases = { "wait", "pause briefly", "wait for ui" },
            Application = "other",
            Status = "verified",
            RiskLevel = "read",
            Version = "1.0.0",
            Inputs =
            {
                new SkillInput { Name = "seconds", Type = "number", Required = false },
            },
            Preconditions = { },
            Postconditions = { "Wait completed" },
            Verification = { "wait tool completed" },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "wait",
                    Description = "Bounded wait",
                    Args = { ["seconds"] = "{{seconds}}" },
                },
            },
        },
        new SkillDefinition
        {
            SkillId = "skill.desktop.observe_ui",
            Name = "Observe UI elements",
            Purpose = "Read interactive UI elements of the active (or named) window.",
            Aliases = { "read ui elements", "observe ui", "list buttons" },
            Application = "other",
            Status = "verified",
            RiskLevel = "read",
            Version = "1.0.0",
            Inputs =
            {
                new SkillInput { Name = "window_title", Type = "string", Required = false },
                new SkillInput { Name = "filter", Type = "string", Required = false },
            },
            Preconditions = { },
            Postconditions = { "Element list returned" },
            Verification = { "ui_elements tool completed" },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "observe_a11y",
                    Description = "List UI elements",
                    Args =
                    {
                        ["window_title"] = "{{window_title}}",
                        ["filter"] = "{{filter}}",
                        ["max"] = "80",
                    },
                },
            },
        },
    };
}
