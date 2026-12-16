namespace DeskPilot.Core.P6.Skills;

/// <summary>User-preferred and effective execution modes for P6 agent turns.</summary>
public enum AgentExecutionMode
{
    /// <summary>Choose Discovery / Skill / Turbo from routing confidence and skill maturity.</summary>
    Auto = 0,
    /// <summary>Full agent loop + vault + experiences (unfamiliar tasks).</summary>
    Discovery = 1,
    /// <summary>Prefer registered skills; LLM only at uncertain decision points.</summary>
    Skill = 2,
    /// <summary>Verified/production_eligible skills only; minimize model; local ops.</summary>
    Turbo = 3,
}

public static class AgentExecutionModeFormat
{
    public static string ToWire(AgentExecutionMode mode) => mode switch
    {
        AgentExecutionMode.Discovery => "discovery",
        AgentExecutionMode.Skill => "skill",
        AgentExecutionMode.Turbo => "turbo",
        _ => "auto",
    };

    public static AgentExecutionMode Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return AgentExecutionMode.Auto;
        return text.Trim().ToLowerInvariant() switch
        {
            "discovery" => AgentExecutionMode.Discovery,
            "skill" => AgentExecutionMode.Skill,
            "turbo" => AgentExecutionMode.Turbo,
            _ => AgentExecutionMode.Auto,
        };
    }

    public static string Display(AgentExecutionMode mode) => mode switch
    {
        AgentExecutionMode.Discovery => "Discovery",
        AgentExecutionMode.Skill => "Skill",
        AgentExecutionMode.Turbo => "Turbo",
        _ => "Auto",
    };
}

/// <summary>Deterministic mode selection from preferred mode + task routing.</summary>
public sealed class ModeSelector
{
    private readonly TaskRouter _router = new();

    public sealed record Decision(
        AgentExecutionMode Preferred,
        AgentExecutionMode Effective,
        string Reason,
        TaskRouter.RouteResult Route,
        bool CanAutoExecute);

    public Decision Decide(AgentExecutionMode preferred, string userMessage, IEnumerable<SkillDefinition> skills)
    {
        var route = _router.Route(userMessage, skills);
        return preferred switch
        {
            AgentExecutionMode.Discovery => new Decision(
                preferred, AgentExecutionMode.Discovery,
                "Forced Discovery mode.", route, CanAutoExecute: false),

            AgentExecutionMode.Turbo => DecideTurbo(preferred, route),

            AgentExecutionMode.Skill => DecideSkill(preferred, route),

            _ => DecideAuto(route),
        };
    }

    private static Decision DecideTurbo(AgentExecutionMode preferred, TaskRouter.RouteResult route)
    {
        if (route.Matched && route.Skill != null &&
            route.Skill.Status is "verified" or "production_eligible" &&
            route.Confidence >= 0.85)
        {
            var ready = InputsReady(route);
            return new Decision(preferred, AgentExecutionMode.Turbo,
                $"Turbo: verified skill `{route.Skill.SkillId}` via {route.Strategy} ({route.Confidence:0.00}).",
                route, CanAutoExecute: ready);
        }

        return new Decision(preferred, AgentExecutionMode.Discovery,
            "Turbo unavailable (no verified high-confidence match); falling back to Discovery.",
            route, CanAutoExecute: false);
    }

    private static Decision DecideSkill(AgentExecutionMode preferred, TaskRouter.RouteResult route)
    {
        if (route.Matched && route.Skill != null && route.Confidence >= 0.45)
        {
            var ready = InputsReady(route) && route.Confidence >= 0.85;
            return new Decision(preferred, AgentExecutionMode.Skill,
                $"Skill mode: `{route.Skill.SkillId}` via {route.Strategy} ({route.Confidence:0.00}).",
                route, CanAutoExecute: ready && route.Skill.Status is "verified" or "production_eligible");
        }

        return new Decision(preferred, AgentExecutionMode.Discovery,
            "Skill mode: no usable match; Discovery fallback.",
            route, CanAutoExecute: false);
    }

    private static Decision DecideAuto(TaskRouter.RouteResult route)
    {
        if (route.Matched && route.Skill != null && route.Confidence >= 0.85 &&
            route.Skill.Status is "verified" or "production_eligible")
        {
            return new Decision(AgentExecutionMode.Auto, AgentExecutionMode.Turbo,
                $"Auto→Turbo: verified `{route.Skill.SkillId}` ({route.Confidence:0.00}).",
                route, CanAutoExecute: InputsReady(route));
        }

        if (route.Matched && route.Skill != null && route.Confidence >= 0.85)
        {
            return new Decision(AgentExecutionMode.Auto, AgentExecutionMode.Skill,
                $"Auto→Skill: candidate/staging `{route.Skill.SkillId}` ({route.Confidence:0.00}) — prefer skill_run; not Turbo.",
                route, CanAutoExecute: false);
        }

        if (route.Matched && route.Skill != null && route.Confidence >= 0.45)
        {
            return new Decision(AgentExecutionMode.Auto, AgentExecutionMode.Skill,
                $"Auto→Skill: weak match `{route.Skill.SkillId}` ({route.Confidence:0.00}).",
                route, CanAutoExecute: false);
        }

        return new Decision(AgentExecutionMode.Auto, AgentExecutionMode.Discovery,
            "Auto→Discovery: no unambiguous skill match.",
            route, CanAutoExecute: false);
    }

    private static bool InputsReady(TaskRouter.RouteResult route)
    {
        if (route.Skill == null) return false;
        foreach (var input in route.Skill.Inputs.Where(i => i.Required))
        {
            if (!route.ExtractedInputs.TryGetValue(input.Name, out var v) || string.IsNullOrWhiteSpace(v))
                return false;
        }
        return true;
    }
}
