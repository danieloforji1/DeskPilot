namespace DeskPilot.Core.Settings;

/// <summary>
/// Primavera P6 / Excel specialist mode for Bloqz Pilot. On by default.
/// <see cref="AutoApproveMutations"/> skips scoped permission waits (SafetyGuard / stop remain).
/// Staging skill ops stay off until explicitly enabled. Vault path auto-discovers or clones
/// https://github.com/danieloforji1/p6-agent-vault when missing.
/// </summary>
public sealed class P6AgentSettings
{
    /// <summary>Master switch. When false, no P6 hooks, memory, or mutation gates run.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Path to a p6-agent-vault clone (directory containing INDEX.md / AGENT_SYSTEM_PROMPT.md).
    /// Empty = try vault.path, then env BLOQZ_P6_VAULT / P6_AGENT_VAULT / DESKPILOT_P6_VAULT,
    /// then common sibling/home clone locations, then auto-clone/seed under LocalAppData.
    /// </summary>
    public string VaultPath { get; set; } = "";

    /// <summary>
    /// When true (default), shallow-clone or seed the Bloqz p6-agent-vault if no local path is found.
    /// Vault knowledge is helpful but optional once runtime skills are seeded; this avoids a blocked first run.
    /// </summary>
    public bool AutoCloneVault { get; set; } = true;

    /// <summary>When true, load AGENT_SYSTEM_PROMPT.md from the vault into the system prompt overlay.</summary>
    public bool UseVaultSystemPrompt { get; set; } = true;

    /// <summary>Retrieve compact experiential memories before each task.</summary>
    public bool RetrieveMemoryBeforeTask { get; set; } = true;

    /// <summary>Record session/tool events into the local memory store.</summary>
    public bool RecordExperiences { get; set; } = true;

    /// <summary>
    /// When true (Bloqz Pilot default), skip scoped mutation approval prompts so the agent runs
    /// continuously. SafetyGuard, dry-run, stop hotkey, and failsafe corner still apply.
    /// Turn off to restore per-mutation permission waits.
    /// </summary>
    public bool AutoApproveMutations { get; set; } = true;

    /// <summary>
    /// When <see cref="AutoApproveMutations"/> is false, require scoped user approval for
    /// high-impact P6/Excel mutation tools. Ignored while auto-approve is on.
    /// Default false because Bloqz Pilot defaults to auto-approve.
    /// </summary>
    public bool RequireScopedApprovalForMutations { get; set; }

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

    /// <summary>
    /// When true (default), Teach Mode records the user's mouse/keyboard on authorized apps via
    /// OS hooks + UIA (not only agent tool calls). Password fields are skipped.
    /// </summary>
    public bool TeachUserCaptureEnabled { get; set; } = true;

    /// <summary>
    /// Teach Finish always runs LLM refine so candidates are parameterized for reuse.
    /// Kept for settings round-trip compatibility; UI does not expose a toggle (always on).
    /// Requires OpenAI-compatible / Anthropic API / Ollama. Falls back to deterministic compile if refine fails.
    /// </summary>
    public bool TeachAiRefineEnabled { get; set; } = true;

    /// <summary>
    /// When skill_run is rejected (staging/inputs) or fails, attempt AI/heuristic heal, register a cleaned
    /// candidate, and tell the agent to retry with required inputs. Part of the getting-better loop.
    /// </summary>
    public bool SkillSelfHealEnabled { get; set; } = true;

    /// <summary>
    /// Optional stronger model id for skill refine/heal (e.g. gpt-4o, claude-opus-…). Empty = active profile model.
    /// </summary>
    public string SkillHealModelOverride { get; set; } = "";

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
