using System.Text.Json.Serialization;

namespace DeskPilot.Core.P6.Skills;

/// <summary>Declarative skill aligned with p6-agent-vault schemas/skill.schema.json (+ V3 runner fields).</summary>
public sealed class SkillDefinition
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = Models.P6Schema.Version;

    [JsonPropertyName("skill_id")]
    public string SkillId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = "";

    /// <summary>Natural-language aliases for deterministic task routing (exact match, case-insensitive).</summary>
    [JsonPropertyName("aliases")]
    public List<string> Aliases { get; set; } = new();

    [JsonPropertyName("application")]
    public string Application { get; set; } = "P6_Professional";

    [JsonPropertyName("environment_compatibility")]
    public List<string> EnvironmentCompatibility { get; set; } = new();

    [JsonPropertyName("status")]
    public string Status { get; set; } = "candidate";

    [JsonPropertyName("risk_level")]
    public string RiskLevel { get; set; } = "read";

    [JsonPropertyName("inputs")]
    public List<SkillInput> Inputs { get; set; } = new();

    [JsonPropertyName("preconditions")]
    public List<string> Preconditions { get; set; } = new();

    [JsonPropertyName("authorization_requirements")]
    public List<string> AuthorizationRequirements { get; set; } = new();

    [JsonPropertyName("workflow")]
    public List<SkillStep> Workflow { get; set; } = new();

    [JsonPropertyName("postconditions")]
    public List<string> Postconditions { get; set; } = new();

    [JsonPropertyName("verification")]
    public List<string> Verification { get; set; } = new();

    [JsonPropertyName("known_limitations")]
    public List<string> KnownLimitations { get; set; } = new();

    [JsonPropertyName("version")]
    public string Version { get; set; } = "0.0.0";

    [JsonPropertyName("mutates_schedule")]
    public bool MutatesSchedule { get; set; }

    [JsonPropertyName("allows_bulk")]
    public bool AllowsBulk { get; set; }

    [JsonPropertyName("stats")]
    public SkillStats? Stats { get; set; }
}

public sealed class SkillInput
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "string";

    [JsonPropertyName("required")]
    public bool Required { get; set; }

    [JsonPropertyName("validation")]
    public string? Validation { get; set; }
}

public sealed class SkillStep
{
    [JsonPropertyName("step")]
    public int Step { get; set; }

    [JsonPropertyName("op")]
    public string Op { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    /// <summary>
    /// Tool arguments for this op. String values may contain {{input_name}} templates.
    /// Unknown keys are passed through to the mapped DeskPilot tool when applicable.
    /// </summary>
    [JsonPropertyName("args")]
    public Dictionary<string, string?> Args { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("expected_state")]
    public string? ExpectedState { get; set; }

    [JsonPropertyName("untested_desktop")]
    public bool UntestedDesktop { get; set; }

    /// <summary>abort (default) | continue | skip</summary>
    [JsonPropertyName("on_failure")]
    public string? OnFailure { get; set; }
}

public sealed class SkillStats
{
    [JsonPropertyName("uses")]
    public int Uses { get; set; }

    [JsonPropertyName("verified_successes")]
    public int VerifiedSuccesses { get; set; }

    [JsonPropertyName("fails")]
    public int Fails { get; set; }
}
