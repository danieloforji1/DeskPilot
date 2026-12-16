using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Getting-better loop: when a skill is blocked or fails, refine it into a safer parameterized candidate.
/// Never auto-verifies; never sets allows_bulk. Registers a healed sibling skill when asked.
/// </summary>
public static class SkillSelfHeal
{
    public sealed record Outcome(
        bool Ok,
        SkillDefinition? Healed,
        string Detail,
        IReadOnlyList<string> Warnings,
        bool Registered);

    public static async Task<Outcome> HealAsync(
        SkillDefinition broken,
        string failureContext,
        AppSettings settings,
        SkillRegistry? registry,
        bool register,
        SkillAiRefiner? refiner = null,
        CancellationToken ct = default)
    {
        var p6 = settings.P6Agent ?? new P6AgentSettings();
        var profile = settings.ActiveProfile;
        if (profile == null)
        {
            var cleanedOnly = SkillDemoCleaner.Clean(broken);
            if (cleanedOnly.Changed)
            {
                var skill = MarkHealed(cleanedOnly.Skill, broken.SkillId);
                if (register && registry != null) registry.Upsert(skill);
                return new Outcome(true, skill, "No provider profile — heuristic cleaner only.", cleanedOnly.Warnings, register && registry != null);
            }
            return new Outcome(false, null, "No active provider profile for AI heal.", Array.Empty<string>(), false);
        }

        refiner ??= new SkillAiRefiner();
        var modelOverride = string.IsNullOrWhiteSpace(p6.SkillHealModelOverride) ? null : p6.SkillHealModelOverride;
        var refined = await refiner.TryRefineAsync(
            broken,
            broken.Purpose,
            broken.Application,
            profile,
            ct,
            failureContext: failureContext,
            modelOverride: modelOverride).ConfigureAwait(false);

        if (!refined.Ok || refined.Skill == null)
            return new Outcome(false, null, refined.Detail, refined.Warnings, false);

        var healed = MarkHealed(refined.Skill, broken.SkillId);
        if (register && registry != null)
            registry.Upsert(healed);

        return new Outcome(true, healed, refined.Detail, refined.Warnings, register && registry != null);
    }

    private static SkillDefinition MarkHealed(SkillDefinition skill, string sourceId)
    {
        if (!skill.SkillId.Contains(".healed.", StringComparison.OrdinalIgnoreCase) &&
            !skill.SkillId.Contains(".ai.", StringComparison.OrdinalIgnoreCase))
        {
            skill.SkillId = skill.SkillId.Contains("candidate", StringComparison.OrdinalIgnoreCase)
                ? skill.SkillId.Replace("skill.candidate.", "skill.candidate.healed.", StringComparison.Ordinal)
                : "skill.candidate.healed." + skill.SkillId.Replace("skill.", "", StringComparison.Ordinal);
        }

        skill.SchemaVersion = Models.P6Schema.Version;
        skill.Status = "candidate";
        skill.AllowsBulk = false;
        skill.KnownLimitations ??= new List<string>();
        if (!skill.KnownLimitations.Any(l => l.Contains("self-heal", StringComparison.OrdinalIgnoreCase)))
            skill.KnownLimitations.Insert(0, "Self-heal from `" + sourceId + "` — human review required; not auto-verified");
        return skill;
    }
}
