namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Maps declarative skill operations to existing DeskPilot tools.
/// Staging-only selectors must remain marked untested_desktop in skill JSON.
/// </summary>
public static class SkillOpMap
{
    public sealed record Mapping(string Op, string DeskPilotTool, string Notes, bool StagingOnly = false);

    public static readonly IReadOnlyList<Mapping> All = new[]
    {
        new Mapping("observe_a11y", "ui_elements", "UI Automation / AT-SPI element tree"),
        new Mapping("observe_ui", "ui_elements", "Element properties via ui_elements filter"),
        new Mapping("screenshot_crop", "zoom", "Cropped/higher-res region"),
        new Mapping("screenshot_full", "screenshot", "Full controlled-monitor capture"),
        new Mapping("keyboard", "press_keys", "Key combinations; prefer over coordinate clicks"),
        new Mapping("ui_click", "click", "Pointer click — prefer a11y-derived coordinates", StagingOnly: true),
        new Mapping("ui_type", "type_text", "Type into focused control"),
        new Mapping("excel_read", "ui_elements", "No dedicated Excel API yet — observe via UIA/screenshot", StagingOnly: true),
        new Mapping("excel_write", "type_text", "No dedicated Excel API yet — gated mutation", StagingOnly: true),
        new Mapping("vault_read", "vault_read", "Notes vault read"),
        new Mapping("validate", "(local)", "Local outcome checks — not an LLM tool"),
        new Mapping("checkpoint", "screenshot", "Observe expected intermediate state"),
        new Mapping("propose", "(local)", "Proposal only; requires scoped approval"),
        new Mapping("apply", "click", "Gated mutation — never auto-approve", StagingOnly: true),
        new Mapping("report", "(local)", "User-facing summary; no desktop tool"),
    };

    private static readonly HashSet<string> KnownOps =
        new(All.Select(m => m.Op), StringComparer.Ordinal);

    public static bool IsKnownOp(string op) => KnownOps.Contains(op);

    public static Mapping? Get(string op) =>
        All.FirstOrDefault(m => string.Equals(m.Op, op, StringComparison.Ordinal));
}
