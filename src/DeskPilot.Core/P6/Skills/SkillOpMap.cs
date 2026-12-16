namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Allowlisted declarative skill operations → DeskPilot tools.
/// Staging-only ops require <c>untested_desktop=true</c> and are blocked unless the runner allows staging.
/// </summary>
public static class SkillOpMap
{
    public sealed record Mapping(
        string Op,
        string DeskPilotTool,
        string Notes,
        bool StagingOnly = false,
        bool LocalOnly = false);

    public static readonly IReadOnlyList<Mapping> All = new[]
    {
        // Generic desktop primitives (prefer these; tested via fake/host tools)
        new Mapping("list_windows", "list_windows", "List top-level windows"),
        new Mapping("focus_window", "focus_window", "Focus window by title/process"),
        new Mapping("observe_a11y", "ui_elements", "UI Automation / AT-SPI element tree"),
        new Mapping("observe_ui", "ui_elements", "Element properties via ui_elements filter"),
        new Mapping("screenshot_crop", "zoom", "Cropped/higher-res region"),
        new Mapping("screenshot_full", "screenshot", "Full controlled-monitor capture"),
        new Mapping("keyboard", "press_keys", "Key combinations; prefer over coordinate clicks"),
        new Mapping("ui_type", "type_text", "Type into focused control"),
        new Mapping("wait", "wait", "Bounded settle wait (seconds)"),
        new Mapping("scroll", "scroll", "Mouse-wheel scroll"),
        new Mapping("move_mouse", "move_mouse", "Pointer move without click"),
        new Mapping("get_clipboard", "get_clipboard", "Read clipboard text"),
        new Mapping("vault_read", "vault_read", "Notes vault read"),

        // Local deterministic ops (no DeskPilot tool / no LLM)
        new Mapping("wait_until", "(local)", "Poll an observe tool until expected_state/contains matches", LocalOnly: true),
        new Mapping("validate", "(local)", "Assert last observation / expected_state", LocalOnly: true),
        new Mapping("checkpoint", "screenshot", "Observe then assert expected_state"),
        new Mapping("propose", "(local)", "Record proposal; does not mutate", LocalOnly: true),
        new Mapping("report", "(local)", "Accumulate user-facing summary", LocalOnly: true),

        // Staging / coordinate / app-specific — not production-ready selectors
        new Mapping("ui_click", "click", "Pointer click — prefer a11y-derived coordinates", StagingOnly: true),
        new Mapping("drag", "drag", "Pointer drag", StagingOnly: true),
        new Mapping("launch", "launch", "Launch app/file/URL", StagingOnly: true),
        new Mapping("set_clipboard", "set_clipboard", "Write clipboard", StagingOnly: true),
        new Mapping("excel_read", "ui_elements", "No dedicated Excel API yet", StagingOnly: true),
        new Mapping("excel_write", "type_text", "No dedicated Excel API yet — gated mutation", StagingOnly: true),
        new Mapping("apply", "click", "Gated mutation — never auto-approve", StagingOnly: true),
    };

    private static readonly Dictionary<string, Mapping> ByOp =
        All.ToDictionary(m => m.Op, StringComparer.Ordinal);

    public static bool IsKnownOp(string op) => ByOp.ContainsKey(op);

    public static Mapping? Get(string op) =>
        ByOp.TryGetValue(op, out var m) ? m : null;

    public static IEnumerable<string> AllowlistedOps => All.Select(m => m.Op);
}
