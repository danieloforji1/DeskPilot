namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Stub Skill Runner: validates definitions and maps ops → DeskPilot tools.
/// Full deterministic execution of all P6 playbooks is out of scope for the first slice.
/// </summary>
public sealed class SkillRunner
{
    public sealed record RunPlan(
        SkillDefinition Skill,
        IReadOnlyList<PlannedStep> Steps,
        IReadOnlyList<string> Warnings);

    public sealed record PlannedStep(
        int Step,
        string Op,
        string? DeskPilotTool,
        string Description,
        bool StagingOnly,
        bool LocalOnly);

    public sealed record RunResult(
        bool Accepted,
        string Message,
        RunPlan? Plan,
        IReadOnlyList<string> Errors);

    /// <summary>Validate and build an execution plan without performing desktop actions.</summary>
    public RunResult Plan(SkillDefinition skill, IReadOnlyDictionary<string, string?>? inputs = null)
    {
        var errors = SkillValidator.Validate(skill).ToList();
        if (skill.Status is "suspended" or "deprecated")
            errors.Add($"skill status '{skill.Status}' is not executable");

        if (inputs != null)
        {
            foreach (var input in skill.Inputs.Where(i => i.Required))
            {
                if (!inputs.TryGetValue(input.Name, out var value) || string.IsNullOrWhiteSpace(value))
                    errors.Add($"missing required input '{input.Name}'");
            }
        }
        else if (skill.Inputs.Any(i => i.Required))
        {
            errors.Add("required inputs were not provided");
        }

        if (errors.Count > 0)
            return new RunResult(false, "Skill validation failed.", null, errors);

        var warnings = new List<string>();
        var steps = new List<PlannedStep>();
        foreach (var step in skill.Workflow.OrderBy(s => s.Step))
        {
            var map = SkillOpMap.Get(step.Op)!;
            bool local = map.DeskPilotTool == "(local)";
            if (map.StagingOnly || step.UntestedDesktop)
                warnings.Add($"Step {step.Step} ({step.Op}) is staging-only / untested desktop — not production-ready.");
            steps.Add(new PlannedStep(step.Step, step.Op, local ? null : map.DeskPilotTool, step.Description, map.StagingOnly || step.UntestedDesktop, local));
        }

        if (skill.MutatesSchedule)
            warnings.Add("Skill mutates schedule data; scoped approval is required at the tool boundary.");

        var plan = new RunPlan(skill, steps, warnings);
        return new RunResult(true,
            "Skill plan validated. Deterministic full runner executes in a later phase; this stub does not drive the desktop.",
            plan, Array.Empty<string>());
    }

    /// <summary>Refuse execution of production mutations in this stub; return the plan only.</summary>
    public RunResult TryRun(SkillDefinition skill, IReadOnlyDictionary<string, string?>? inputs = null)
    {
        var planned = Plan(skill, inputs);
        if (!planned.Accepted) return planned;
        return new RunResult(false,
            "Skill Runner stub: execution is not enabled in this DeskPilot build. Use Plan() and the agent loop; full runner comes next.",
            planned.Plan,
            new[] { "skill_runner_stub" });
    }
}
