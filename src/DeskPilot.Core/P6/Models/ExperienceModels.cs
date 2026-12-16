using System.Text.Json.Serialization;

namespace DeskPilot.Core.P6.Models;

/// <summary>Structured experience record aligned with p6-agent-vault schemas/experience.schema.json.</summary>
public sealed class ExperienceRecord
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = P6Schema.Version;

    [JsonPropertyName("experience_id")]
    public string ExperienceId { get; set; } = "";

    [JsonPropertyName("task_type")]
    public string TaskType { get; set; } = "general";

    [JsonPropertyName("application")]
    public string Application { get; set; } = "other";

    [JsonPropertyName("environment_id")]
    public string? EnvironmentId { get; set; }

    [JsonPropertyName("workflow_id")]
    public string? WorkflowId { get; set; }

    [JsonPropertyName("intent")]
    public string Intent { get; set; } = "";

    [JsonPropertyName("risk_level")]
    public string? RiskLevel { get; set; }

    [JsonPropertyName("expected_outcome")]
    public string? ExpectedOutcome { get; set; }

    [JsonPropertyName("attempted_strategy")]
    public string? AttemptedStrategy { get; set; }

    [JsonPropertyName("observed_outcome")]
    public string? ObservedOutcome { get; set; }

    [JsonPropertyName("initial_state_summary")]
    public string? InitialStateSummary { get; set; }

    [JsonPropertyName("planned_actions")]
    public List<string> PlannedActions { get; set; } = new();

    [JsonPropertyName("tool_calls")]
    public List<ExperienceToolCall> ToolCalls { get; set; } = new();

    [JsonPropertyName("unexpected_observations")]
    public List<string> UnexpectedObservations { get; set; } = new();

    [JsonPropertyName("status")]
    public string Status { get; set; } = "outcome_uncertain";

    [JsonPropertyName("failure_category")]
    public string? FailureCategory { get; set; }

    [JsonPropertyName("root_cause")]
    public string? RootCause { get; set; }

    [JsonPropertyName("root_cause_certainty")]
    public string? RootCauseCertainty { get; set; }

    [JsonPropertyName("recovery_strategy")]
    public string? RecoveryStrategy { get; set; }

    [JsonPropertyName("recovery_attempts")]
    public List<string> RecoveryAttempts { get; set; } = new();

    [JsonPropertyName("human_interventions")]
    public List<string> HumanInterventions { get; set; } = new();

    [JsonPropertyName("verification")]
    public ExperienceVerification? Verification { get; set; }

    [JsonPropertyName("lesson")]
    public string? Lesson { get; set; }

    [JsonPropertyName("lesson_id")]
    public string? LessonId { get; set; }

    [JsonPropertyName("confidence")]
    public string Confidence { get; set; } = "unverified";

    [JsonPropertyName("scope")]
    public string? Scope { get; set; }

    [JsonPropertyName("model_calls")]
    public int? ModelCalls { get; set; }

    [JsonPropertyName("tokens")]
    public ExperienceTokens? Tokens { get; set; }

    [JsonPropertyName("estimated_api_cost")]
    public double? EstimatedApiCost { get; set; }

    [JsonPropertyName("cost_is_estimated")]
    public bool CostIsEstimated { get; set; } = true;

    [JsonPropertyName("execution_time_ms")]
    public int? ExecutionTimeMs { get; set; }

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = "";

    [JsonPropertyName("evidence_refs")]
    public List<string> EvidenceRefs { get; set; } = new();

    [JsonPropertyName("layer1_touch")]
    public bool Layer1Touch { get; set; }
}

public sealed class ExperienceToolCall
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("result")]
    public string Result { get; set; } = "fail";

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }
}

public sealed class ExperienceVerification
{
    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("passed")]
    public bool? Passed { get; set; }

    [JsonPropertyName("independent")]
    public bool Independent { get; set; }

    [JsonPropertyName("evidence_refs")]
    public List<string> EvidenceRefs { get; set; } = new();
}

public sealed class ExperienceTokens
{
    [JsonPropertyName("input")]
    public int? Input { get; set; }

    [JsonPropertyName("cached_input")]
    public int? CachedInput { get; set; }

    [JsonPropertyName("output")]
    public int? Output { get; set; }

    [JsonPropertyName("reasoning")]
    public int? Reasoning { get; set; }

    [JsonPropertyName("measured")]
    public bool Measured { get; set; }
}

/// <summary>Compact retrieval hit for prompt injection.</summary>
public sealed class MemoryHit
{
    public string ExperienceId { get; init; } = "";
    public string TaskType { get; init; } = "";
    public string Status { get; init; } = "";
    public string Intent { get; init; } = "";
    public string? Lesson { get; init; }
    public string? FailureCategory { get; init; }
    public string Confidence { get; init; } = "unverified";
    public string Timestamp { get; init; } = "";
    public double Score { get; init; }
}
