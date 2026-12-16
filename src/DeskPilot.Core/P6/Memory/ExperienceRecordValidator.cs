using DeskPilot.Core.P6.Models;

namespace DeskPilot.Core.P6.Memory;

public static class ExperienceRecordValidator
{
    private static readonly HashSet<string> Statuses = new(StringComparer.Ordinal)
    {
        "verified_success", "partial_success", "failed", "blocked_permissions",
        "blocked_environment", "user_cancelled", "awaiting_approval", "outcome_uncertain",
    };

    private static readonly HashSet<string> Applications = new(StringComparer.Ordinal)
    {
        "P6_Professional", "Excel", "both", "other",
    };

    private static readonly HashSet<string> ToolResults = new(StringComparer.Ordinal)
    {
        "success", "partial", "fail", "skipped", "blocked",
    };

    public static void ValidateOrThrow(ExperienceRecord record)
    {
        var errors = Validate(record);
        if (errors.Count > 0)
            throw new ArgumentException("Invalid experience record: " + string.Join("; ", errors));
    }

    public static IReadOnlyList<string> Validate(ExperienceRecord record)
    {
        var errors = new List<string>();
        if (record.SchemaVersion != P6Schema.Version)
            errors.Add($"schema_version must be {P6Schema.Version}");
        if (string.IsNullOrWhiteSpace(record.ExperienceId))
            errors.Add("experience_id required");
        if (string.IsNullOrWhiteSpace(record.TaskType))
            errors.Add("task_type required");
        if (string.IsNullOrWhiteSpace(record.Intent))
            errors.Add("intent required");
        if (string.IsNullOrWhiteSpace(record.Timestamp))
            errors.Add("timestamp required");
        if (!Applications.Contains(record.Application))
            errors.Add("application invalid");
        if (!Statuses.Contains(record.Status))
            errors.Add("status invalid");
        if (record.Status == "verified_success" && record.Verification?.Passed != true)
            errors.Add("verified_success requires verification.passed=true");
        if (record.Status == "verified_success" && record.Verification?.Independent != true)
            errors.Add("verified_success requires independent verification");
        foreach (var call in record.ToolCalls)
        {
            if (string.IsNullOrWhiteSpace(call.Name)) errors.Add("tool_calls.name required");
            if (!ToolResults.Contains(call.Result)) errors.Add($"tool_calls.result invalid: {call.Result}");
        }
        return errors;
    }
}
