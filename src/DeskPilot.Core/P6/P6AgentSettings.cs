namespace DeskPilot.Core.Settings;

/// <summary>
/// Feature-flagged P6 specialist mode. Off by default so upstream DeskPilot behavior is unchanged
/// until the user points at a p6-agent-vault and enables the mode.
/// </summary>
public sealed class P6AgentSettings
{
    /// <summary>Master switch. When false, no P6 hooks, memory, or mutation gates run.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Path to a p6-agent-vault clone (directory containing INDEX.md / AGENT_SYSTEM_PROMPT.md).
    /// When empty, falls back to Vault.Path if that folder looks like a P6 vault.
    /// </summary>
    public string VaultPath { get; set; } = "";

    /// <summary>When true, load AGENT_SYSTEM_PROMPT.md from the vault into the system prompt overlay.</summary>
    public bool UseVaultSystemPrompt { get; set; } = true;

    /// <summary>Retrieve compact experiential memories before each task.</summary>
    public bool RetrieveMemoryBeforeTask { get; set; } = true;

    /// <summary>Record session/tool events into the local memory store.</summary>
    public bool RecordExperiences { get; set; } = true;

    /// <summary>Require scoped user approval for high-impact P6/Excel mutation tools.</summary>
    public bool RequireScopedApprovalForMutations { get; set; } = true;

    /// <summary>Max memory hits injected into the turn context.</summary>
    public int MaxMemoryHits { get; set; } = 5;

    /// <summary>
    /// Optional override for the SQLite memory database path. Empty = AppPaths.LocalRoot/p6-memory.db.
    /// </summary>
    public string MemoryDbPath { get; set; } = "";

    /// <summary>Default task application tag when classification is ambiguous.</summary>
    public string DefaultApplication { get; set; } = "P6_Professional";

    /// <summary>Expose skill_list / skill_plan / skill_run / skill_route tools and enable the deterministic runner.</summary>
    public bool SkillRunnerEnabled { get; set; } = true;

    /// <summary>
    /// Directory for persistent *.skill.json files. Empty = %LocalAppData%/DeskPilot/skills (or portable equivalent).
    /// </summary>
    public string SkillRegistryPath { get; set; } = "";

    /// <summary>Allow staging/untested_desktop ops in skill_run (default false — production-safe).</summary>
    public bool AllowStagingSkillOps { get; set; }

    /// <summary>When true, skill_run only accepts verified/production_eligible skills (Turbo-style).</summary>
    public bool SkillRunnerRequireVerified { get; set; }

    /// <summary>
    /// When true and routing confidence is high, prepend a hint that skill_run can execute without per-op LLM.
    /// Does not auto-execute (user/model still invokes skill_run, or a future Skill/Turbo mode may).
    /// </summary>
    public bool SuggestRoutedSkills { get; set; } = true;

    /// <summary>Experimental Teach Mode (tools + WPF window). Off by default.</summary>
    public bool TeachModeEnabled { get; set; }

    /// <summary>Experimental Video Learning (local ingest + optional deps). Off by default.</summary>
    public bool VideoLearningEnabled { get; set; }

    /// <summary>Experimental measured-only performance summary tools/UI. Off by default.</summary>
    public bool PerformanceUiEnabled { get; set; }

    /// <summary>
    /// Preferred execution mode: auto | discovery | skill | turbo (default auto).
    /// </summary>
    public string ExecutionMode { get; set; } = "auto";

    /// <summary>
    /// When true (default), Turbo / Auto→Turbo may run a matched verified skill locally without an LLM turn
    /// if required inputs were extracted. SafetyGuard and mutation gates still apply.
    /// </summary>
    public bool AutoExecuteRoutedSkills { get; set; } = true;
}
