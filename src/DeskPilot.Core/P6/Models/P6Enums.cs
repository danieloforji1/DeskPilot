namespace DeskPilot.Core.P6.Models;

/// <summary>Final task outcomes from p6-agent-vault schemas/experience.schema.json. Never treat uncertain as success.</summary>
public enum ExperienceStatus
{
    VerifiedSuccess,
    PartialSuccess,
    Failed,
    BlockedPermissions,
    BlockedEnvironment,
    UserCancelled,
    AwaitingApproval,
    OutcomeUncertain,
}

public enum P6Application
{
    P6Professional,
    Excel,
    Both,
    Other,
}

public enum MemoryConfidence
{
    Authoritative,
    Verified,
    Corroborated,
    EnvironmentSpecific,
    UserPreference,
    Candidate,
    Unverified,
    Contradicted,
    Stale,
    Deprecated,
}

public enum SkillLifecycleStatus
{
    Discovered,
    Candidate,
    Validated,
    Verified,
    ProductionEligible,
    Suspended,
    Deprecated,
}

public enum SkillRiskLevel
{
    Read,
    Low,
    Medium,
    High,
    Critical,
}

public static class P6Schema
{
    public const string Version = "2.0.0";

    public static string FormatStatus(ExperienceStatus status) => status switch
    {
        ExperienceStatus.VerifiedSuccess => "verified_success",
        ExperienceStatus.PartialSuccess => "partial_success",
        ExperienceStatus.Failed => "failed",
        ExperienceStatus.BlockedPermissions => "blocked_permissions",
        ExperienceStatus.BlockedEnvironment => "blocked_environment",
        ExperienceStatus.UserCancelled => "user_cancelled",
        ExperienceStatus.AwaitingApproval => "awaiting_approval",
        ExperienceStatus.OutcomeUncertain => "outcome_uncertain",
        _ => "outcome_uncertain",
    };

    public static ExperienceStatus ParseStatus(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "verified_success" => ExperienceStatus.VerifiedSuccess,
        "partial_success" => ExperienceStatus.PartialSuccess,
        "failed" => ExperienceStatus.Failed,
        "blocked_permissions" => ExperienceStatus.BlockedPermissions,
        "blocked_environment" => ExperienceStatus.BlockedEnvironment,
        "user_cancelled" => ExperienceStatus.UserCancelled,
        "awaiting_approval" => ExperienceStatus.AwaitingApproval,
        "outcome_uncertain" => ExperienceStatus.OutcomeUncertain,
        _ => ExperienceStatus.OutcomeUncertain,
    };

    public static bool IsSuccess(ExperienceStatus status) =>
        status is ExperienceStatus.VerifiedSuccess or ExperienceStatus.PartialSuccess;

    public static string FormatApplication(P6Application app) => app switch
    {
        P6Application.P6Professional => "P6_Professional",
        P6Application.Excel => "Excel",
        P6Application.Both => "both",
        _ => "other",
    };

    public static string FormatConfidence(MemoryConfidence c) => c switch
    {
        MemoryConfidence.Authoritative => "authoritative",
        MemoryConfidence.Verified => "verified",
        MemoryConfidence.Corroborated => "corroborated",
        MemoryConfidence.EnvironmentSpecific => "environment_specific",
        MemoryConfidence.UserPreference => "user_preference",
        MemoryConfidence.Candidate => "candidate",
        MemoryConfidence.Unverified => "unverified",
        MemoryConfidence.Contradicted => "contradicted",
        MemoryConfidence.Stale => "stale",
        MemoryConfidence.Deprecated => "deprecated",
        _ => "unverified",
    };
}
