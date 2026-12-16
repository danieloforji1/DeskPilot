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
}
