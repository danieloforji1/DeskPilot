namespace DeskPilot.Core.P6.Skills;

public static class SkillValidator
{
    private static readonly HashSet<string> Statuses = new(StringComparer.Ordinal)
    {
        "discovered", "candidate", "validated", "verified", "production_eligible", "suspended", "deprecated",
    };

    private static readonly HashSet<string> RiskLevels = new(StringComparer.Ordinal)
    {
        "read", "low", "medium", "high", "critical",
    };

    private static readonly HashSet<string> Applications = new(StringComparer.Ordinal)
    {
        "P6_Professional", "Excel", "both", "other",
    };

    private static readonly HashSet<string> OnFailure = new(StringComparer.OrdinalIgnoreCase)
    {
        "abort", "continue", "skip",
    };

    public static IReadOnlyList<string> Validate(SkillDefinition skill)
    {
        var errors = new List<string>();
        if (skill.SchemaVersion != Models.P6Schema.Version)
            errors.Add($"schema_version must be {Models.P6Schema.Version}");
        if (string.IsNullOrWhiteSpace(skill.SkillId) || !skill.SkillId.StartsWith("skill.", StringComparison.Ordinal))
            errors.Add("skill_id must match skill.*");
        if (string.IsNullOrWhiteSpace(skill.Name)) errors.Add("name required");
        if (string.IsNullOrWhiteSpace(skill.Purpose)) errors.Add("purpose required");
        if (string.IsNullOrWhiteSpace(skill.Version)) errors.Add("version required");
        if (!Applications.Contains(skill.Application)) errors.Add("application invalid");
        if (!Statuses.Contains(skill.Status)) errors.Add("status invalid");
        if (!RiskLevels.Contains(skill.RiskLevel)) errors.Add("risk_level invalid");
        if (skill.Workflow == null || skill.Workflow.Count == 0) errors.Add("workflow required");
        if (skill.Preconditions == null) errors.Add("preconditions required");
        if (skill.Postconditions == null) errors.Add("postconditions required");
        if (skill.Verification == null) errors.Add("verification required");
        if (skill.Inputs == null) errors.Add("inputs required");
        if (skill.Aliases == null) errors.Add("aliases required");

        if (skill.Workflow != null)
        {
            var steps = new HashSet<int>();
            foreach (var step in skill.Workflow)
            {
                if (step.Step < 1) errors.Add($"step {step.Step}: step number must be >= 1");
                if (!steps.Add(step.Step)) errors.Add($"duplicate step number {step.Step}");
                if (string.IsNullOrWhiteSpace(step.Description)) errors.Add($"step {step.Step}: description required");
                if (!SkillOpMap.IsKnownOp(step.Op))
                    errors.Add($"step {step.Step}: unknown op '{step.Op}' (not allowlisted)");
                var map = SkillOpMap.Get(step.Op);
                if (map?.StagingOnly == true && !step.UntestedDesktop)
                    errors.Add($"step {step.Step}: op '{step.Op}' is staging-only; set untested_desktop=true");
                if (!string.IsNullOrWhiteSpace(step.OnFailure) && !OnFailure.Contains(step.OnFailure))
                    errors.Add($"step {step.Step}: on_failure must be abort|continue|skip");
            }
        }

        if (skill.Status is "production_eligible" or "verified")
        {
            if (skill.Workflow?.Any(s => s.UntestedDesktop) == true)
                errors.Add("verified/production skills must not include untested_desktop steps");
            if (skill.MutatesSchedule && skill.RiskLevel is "read" or "low")
                errors.Add("mutates_schedule requires risk_level medium+");
        }

        if (skill.AllowsBulk && skill.Status is not ("verified" or "production_eligible"))
            errors.Add("allows_bulk only permitted for verified/production_eligible skills");

        return errors;
    }

    public static void ValidateOrThrow(SkillDefinition skill)
    {
        var errors = Validate(skill);
        if (errors.Count > 0)
            throw new ArgumentException("Invalid skill: " + string.Join("; ", errors));
    }

    public static IReadOnlyList<string> ValidateInputs(SkillDefinition skill, IReadOnlyDictionary<string, string?>? inputs)
    {
        var errors = new List<string>();
        inputs ??= new Dictionary<string, string?>();
        foreach (var input in skill.Inputs)
        {
            inputs.TryGetValue(input.Name, out var value);
            if (input.Required && string.IsNullOrWhiteSpace(value))
                errors.Add($"missing required input '{input.Name}'");
        }
        return errors;
    }
}
