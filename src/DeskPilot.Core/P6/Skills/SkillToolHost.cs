using System.Text;
using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6.Performance;
using DeskPilot.Core.Runtime;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Exposes skill_list / skill_plan / skill_run tools. <c>skill_run</c> executes the full workflow
/// deterministically through the desktop tool host — no LLM between ops.
/// </summary>
public sealed class SkillToolHost : IToolHost
{
    private readonly Func<AppSettings> _settings;
    private readonly Func<IToolHost> _desktopTools;
    private readonly Func<SkillRegistry?> _registry;
    private readonly SkillRunner _runner;
    private readonly AgentRunControl? _control;
    private readonly Func<PerformanceMetricsStore?>? _perf;
    private readonly Func<ExperienceRecorder?>? _recorder;
    private readonly TaskRouter _router = new();

    public SkillToolHost(
        Func<AppSettings> settings,
        Func<IToolHost> desktopTools,
        Func<SkillRegistry?> registry,
        SkillRunner runner,
        AgentRunControl? control = null,
        Func<PerformanceMetricsStore?>? perf = null,
        Func<ExperienceRecorder?>? recorder = null)
    {
        _settings = settings;
        _desktopTools = desktopTools;
        _registry = registry;
        _runner = runner;
        _control = control;
        _perf = perf;
        _recorder = recorder;
    }

    public IReadOnlyList<ToolSpec> GetTools()
    {
        var p6 = _settings().P6Agent ?? new P6AgentSettings();
        if (!p6.Enabled || !p6.SkillRunnerEnabled) return Array.Empty<ToolSpec>();

        return new[]
        {
            ToolSpec.Create("skill_list",
                "List registered declarative desktop skills (id, name, status, aliases). Deterministic; no desktop actions.",
                """{"type":"object","properties":{}}"""),
            ToolSpec.Create("skill_plan",
                "Validate a skill and show the deterministic execution plan without running desktop actions.",
                """{"type":"object","properties":{"skill_id":{"type":"string","description":"Skill id, e.g. skill.desktop.list_windows"},"inputs":{"type":"object","description":"Skill input values as string fields"}},"required":["skill_id"]}"""),
            ToolSpec.Create("skill_run",
                "Run a registered skill deterministically through Bloqz Pilot tools (SafetyGuard applies). No LLM between skill ops. Prefer verified generic desktop skills; staging/untested ops require p6Agent.allowStagingSkillOps.",
                """{"type":"object","properties":{"skill_id":{"type":"string","description":"Skill id"},"inputs":{"type":"object","description":"Skill input values as string fields"}},"required":["skill_id"]}"""),
            ToolSpec.Create("skill_route",
                "Deterministically match a user request to a registered skill (alias/keywords). Does not invent project or activity ids.",
                """{"type":"object","properties":{"message":{"type":"string","description":"User request text"}},"required":["message"]}"""),
        };
    }

    public async Task<ToolResult> ExecuteAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        var registry = _registry();
        if (registry == null)
            return ToolResult.Error("Skill registry is not ready. Enable p6Agent and restart the turn.");

        return name switch
        {
            "skill_list" => List(registry),
            "skill_plan" => Plan(registry, arguments),
            "skill_route" => Route(registry, arguments),
            "skill_run" => await RunAsync(registry, arguments, ct).ConfigureAwait(false),
            _ => ToolResult.Error($"Unknown skill tool '{name}'."),
        };
    }

    private static ToolResult List(SkillRegistry registry)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Registered skills:");
        foreach (var s in registry.List())
        {
            sb.Append("- ").Append(s.SkillId).Append(" [").Append(s.Status).Append("/").Append(s.RiskLevel).Append("] ")
                .Append(s.Name);
            if (s.Aliases.Count > 0) sb.Append(" — aliases: ").Append(string.Join(", ", s.Aliases));
            sb.AppendLine();
        }
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private ToolResult Plan(SkillRegistry registry, JsonElement arguments)
    {
        if (!TryGetSkill(registry, arguments, out var skill, out var inputs, out var error))
            return ToolResult.Error(error!);
        var options = RunOptionsFromSettings();
        var plan = _runner.Plan(skill!, inputs, options);
        if (!plan.Accepted)
            return ToolResult.Error("Plan failed: " + string.Join("; ", plan.Errors));
        var sb = new StringBuilder();
        sb.AppendLine($"Plan for {skill!.SkillId} ({skill.Status}):");
        foreach (var step in plan.Plan!.Steps)
            sb.AppendLine($"  {step.Step}. {step.Op} → {step.DeskPilotTool ?? "(local)"} — {step.Description}");
        foreach (var w in plan.Plan.Warnings)
            sb.AppendLine("  warning: " + w);
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private ToolResult Route(SkillRegistry registry, JsonElement arguments)
    {
        var message = ReadString(arguments, "message") ?? "";
        var result = _router.Route(message, registry.List());
        var sb = new StringBuilder();
        if (!result.Matched || result.Skill == null)
        {
            sb.AppendLine("No skill match.");
            sb.AppendLine("fallback: " + (result.FallbackReason ?? "unmatched"));
            return ToolResult.Ok(sb.ToString().TrimEnd());
        }
        sb.AppendLine($"matched: {result.Skill.SkillId}");
        sb.AppendLine($"confidence: {result.Confidence:0.00}");
        sb.AppendLine($"strategy: {result.Strategy}");
        sb.AppendLine("evidence: " + string.Join(", ", result.Evidence));
        if (result.ExtractedInputs.Count > 0)
        {
            sb.AppendLine("inputs:");
            foreach (var (k, v) in result.ExtractedInputs)
                sb.AppendLine($"  {k}: {v ?? "(null)"}");
        }
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private async Task<ToolResult> RunAsync(SkillRegistry registry, JsonElement arguments, CancellationToken ct)
    {
        if (!TryGetSkill(registry, arguments, out var skill, out var inputs, out var error))
            return ToolResult.Error(error!);

        _recorder?.Invoke()?.SetSkillContext(skill!.SkillId);

        var options = RunOptionsFromSettings();
        var result = await _runner.RunAsync(skill!, inputs, _desktopTools(), options, _control, ct).ConfigureAwait(false);
        if (!result.Accepted)
            return ToolResult.Error("skill_run rejected: " + string.Join("; ", result.Errors));

        var sb = new StringBuilder();
        sb.AppendLine(result.Completed ? "SKILL_COMPLETED" : "SKILL_FAILED");
        sb.AppendLine(result.Message);
        sb.AppendLine($"duration_ms: {(int)result.Duration.TotalMilliseconds}");
        foreach (var step in result.Steps)
            sb.AppendLine($"  step {step.Step} {step.Op}: {(step.Ok ? "ok" : step.Skipped ? "skipped" : "fail")} — {step.Message}");
        if (!string.IsNullOrWhiteSpace(result.Report))
        {
            sb.AppendLine("report:");
            sb.AppendLine(result.Report);
        }

        // Update simple stats on disk (best-effort).
        try
        {
            skill!.Stats ??= new SkillStats();
            skill.Stats.Uses++;
            if (result.Completed) skill.Stats.VerifiedSuccesses++;
            else skill.Stats.Fails++;
            registry.Upsert(skill);
        }
        catch (Exception)
        {
            // non-fatal
        }

        try
        {
            _perf?.Invoke()?.Record(new PerformanceMetricsStore.MetricSample
            {
                Kind = "skill_run",
                SkillId = skill!.SkillId,
                DurationMs = (int)result.Duration.TotalMilliseconds,
                Ops = result.Steps.Count(s => !s.Skipped),
                ModelCalls = 0, // deterministic runner: no LLM between ops
                Completed = result.Completed,
                Measured = true,
            });
        }
        catch (Exception)
        {
            // non-fatal
        }

        return result.Completed ? ToolResult.Ok(sb.ToString().TrimEnd()) : ToolResult.Error(sb.ToString().TrimEnd());
    }

    private SkillRunner.RunOptions RunOptionsFromSettings()
    {
        var p6 = _settings().P6Agent ?? new P6AgentSettings();
        return new SkillRunner.RunOptions(
            AllowStagingOps: p6.AllowStagingSkillOps,
            RequireVerifiedStatus: p6.SkillRunnerRequireVerified,
            MaxOps: Math.Clamp(_settings().Safety?.MaxStepsPerTurn ?? 80, 1, 500));
    }

    private static bool TryGetSkill(
        SkillRegistry registry,
        JsonElement arguments,
        out SkillDefinition? skill,
        out Dictionary<string, string?> inputs,
        out string? error)
    {
        skill = null;
        inputs = new Dictionary<string, string?>(StringComparer.Ordinal);
        error = null;
        var id = ReadString(arguments, "skill_id");
        if (string.IsNullOrWhiteSpace(id))
        {
            error = "skill_id is required.";
            return false;
        }
        skill = registry.Get(id);
        if (skill == null)
        {
            error = $"Unknown skill_id '{id}'.";
            return false;
        }
        if (arguments.ValueKind == JsonValueKind.Object &&
            arguments.TryGetProperty("inputs", out var inputsEl) &&
            inputsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in inputsEl.EnumerateObject())
                inputs[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()
                    : prop.Value.GetRawText();
        }
        return true;
    }

    private static string? ReadString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;
        if (!args.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }
}
