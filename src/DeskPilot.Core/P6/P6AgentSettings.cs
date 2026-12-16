namespace DeskPilot.Core.Settings;

/// <summary>
/// Primavera P6 / Excel specialist mode for Bloqz Pilot. On by default with staging-safe
/// mutation gates: SafetyGuard, scoped approval, and <see cref="AllowStagingSkillOps"/> remain
/// required for high-impact edits. Point <see cref="VaultPath"/> (or env BLOQZ_P6_VAULT) at a
/// p6-agent-vault clone when auto-discovery does not find one.
/// </summary>
public sealed class P6AgentSettings
{
    /// <summary>Master switch. When false, no P6 hooks, memory, or mutation gates run.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Path to a p6-agent-vault clone (directory containing INDEX.md / AGENT_SYSTEM_PROMPT.md).
    /// Empty = try vault.path, then env BLOQZ_P6_VAULT / P6_AGENT_VAULT / DESKPILOT_P6_VAULT,
    /// then common sibling/home clone locations.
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

    /// <summary>
    /// Allow staging/untested_desktop ops in skill_run. Default false — production-safe; turn on only
    /// when intentionally testing candidate P6/Excel skills.
    /// </summary>
    public bool AllowStagingSkillOps { get; set; }

    /// <summary>When true, skill_run only accepts verified/production_eligible skills (Turbo-style).</summary>
    public bool SkillRunnerRequireVerified { get; set; }

    /// <summary>
    /// When true and routing confidence is high, prepend a hint that skill_run can execute without per-op LLM.
    /// </summary>
    public bool SuggestRoutedSkills { get; set; } = true;

    /// <summary>Teach Mode (tools + WPF window). On by default in Bloqz Pilot.</summary>
    public bool TeachModeEnabled { get; set; } = true;

    /// <summary>Video Learning (local ingest + optional deps). On by default; no remote download.</summary>
    public bool VideoLearningEnabled { get; set; } = true;

    /// <summary>Measured-only performance summary tools/UI. On by default.</summary>
    public bool PerformanceUiEnabled { get; set; } = true;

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
