using System.Text.Json;
using DeskPilot.Core.P6.Learning;
using DeskPilot.Core.P6.Skills;

namespace DeskPilot.Core.P6.Teach;

public enum TeachState { Idle, Recording, Paused, Finished }

public sealed class TeachStep
{
    public int Index { get; set; }
    public string Op { get; set; } = "";
    public string Description { get; set; } = "";
    public Dictionary<string, string?> Args { get; set; } = new(StringComparer.Ordinal);
    public bool UntestedDesktop { get; set; }
    public bool Removed { get; set; }
    public string? SourceTool { get; set; }
    public string? ElementName { get; set; }
}

/// <summary>
/// UIA-first teach capture for authorized apps only. Records agent tool calls and/or user
/// demonstration via <see cref="ITeachUserCapture"/>. Password-like fields are skipped.
/// Produces candidate skills via <see cref="SkillCompiler"/>.
/// </summary>
public sealed class TeachSession
{
    private readonly object _gate = new();
    private readonly List<TeachStep> _steps = new();
    private readonly HashSet<string> _authorizedProcesses = new(StringComparer.OrdinalIgnoreCase);

    public TeachState State { get; private set; } = TeachState.Idle;
    public string TaskDescription { get; private set; } = "";
    public string Application { get; private set; } = "other";
    public bool IsRecording => State == TeachState.Recording;

    /// <summary>Raised after steps or state change (may be off the UI thread).</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<string> AuthorizedProcesses
    {
        get { lock (_gate) return _authorizedProcesses.ToList(); }
    }

    public IReadOnlyList<TeachStep> Steps
    {
        get { lock (_gate) return _steps.Select(Clone).ToList(); }
    }

    public int LiveStepCount
    {
        get { lock (_gate) return _steps.Count(s => !s.Removed); }
    }

    public void Start(string taskDescription, string application, IEnumerable<string> authorizedProcesses)
    {
        lock (_gate)
        {
            _steps.Clear();
            _authorizedProcesses.Clear();
            foreach (var p in authorizedProcesses)
            {
                var name = StripExe((p ?? "").Trim());
                if (name.Length > 0) _authorizedProcesses.Add(name);
            }
            if (_authorizedProcesses.Count == 0)
                throw new InvalidOperationException("Teach Mode requires at least one authorized process name.");
            TaskDescription = (taskDescription ?? "").Trim();
            if (TaskDescription.Length == 0) throw new InvalidOperationException("Task description required.");
            Application = string.IsNullOrWhiteSpace(application) ? "other" : application.Trim();
            State = TeachState.Recording;
        }
        RaiseChanged();
    }

    public void Pause()
    {
        lock (_gate) { if (State == TeachState.Recording) State = TeachState.Paused; }
        RaiseChanged();
    }

    public void Resume()
    {
        lock (_gate) { if (State == TeachState.Paused) State = TeachState.Recording; }
        RaiseChanged();
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _steps.Clear();
            State = TeachState.Idle;
            TaskDescription = "";
        }
        RaiseChanged();
    }

    /// <summary>True when <paramref name="processName"/> is on the teach allowlist (exe suffix optional).</summary>
    public bool IsAuthorizedProcess(string? processName)
    {
        lock (_gate) return IsAuthorized(processName);
    }

    /// <summary>
    /// Record a desktop tool call observed during an authorized teach session.
    /// Prefer ui_elements (a11y) over click coordinates. Skip password-like typing.
    /// </summary>
    public bool TryRecordTool(string toolName, JsonElement arguments, string? resultText, string? foregroundProcess)
    {
        lock (_gate)
        {
            if (State != TeachState.Recording) return false;
            // When process is known, enforce allowlist. Agent-driven teach may omit process —
            // the session Start() already required authorized process names from the user.
            if (!string.IsNullOrWhiteSpace(foregroundProcess) && !IsAuthorized(foregroundProcess))
                return false;

            if (toolName == "type_text")
            {
                var text = ReadString(arguments, "text") ?? "";
                if (LooksLikeSecret(text) || LooksLikePasswordField(resultText))
                    return false; // never capture credentials
            }

            if (!SkillCompilerToolMap.TryMap(toolName, out var op, out var staging))
                return false;

            var args = ExtractArgs(toolName, arguments);
            // Prefer storing element name from ui_elements over raw coords when available.
            string? elementName = null;
            if (toolName == "ui_elements")
                elementName = ReadString(arguments, "filter");

            _steps.Add(new TeachStep
            {
                Index = _steps.Count + 1,
                Op = op,
                Description = Describe(toolName, args, elementName),
                Args = args,
                UntestedDesktop = staging,
                SourceTool = toolName,
                ElementName = elementName,
            });
        }
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Record a user demonstration step (mouse/keyboard/UIA). Requires Recording state,
    /// authorized process when known, and rejects password contexts / secret-looking type text.
    /// </summary>
    public bool TryRecordUserAction(
        string op,
        string description,
        Dictionary<string, string?>? args,
        string? processName,
        bool untested = false,
        bool passwordContext = false,
        string? elementName = null,
        string source = "user_capture")
    {
        lock (_gate)
        {
            if (State != TeachState.Recording) return false;
            if (passwordContext) return false;
            if (!string.IsNullOrWhiteSpace(processName) && !IsAuthorized(processName)) return false;
            if (!SkillOpMap.IsKnownOp(op)) return false;

            var map = args ?? new Dictionary<string, string?>(StringComparer.Ordinal);
            if (string.Equals(op, "ui_type", StringComparison.OrdinalIgnoreCase))
            {
                var text = map.TryGetValue("text", out var t) ? t ?? "" : "";
                if (LooksLikeSecret(text)) return false;
            }

            _steps.Add(new TeachStep
            {
                Index = _steps.Count + 1,
                Op = op,
                Description = description,
                Args = map,
                UntestedDesktop = untested || (SkillOpMap.Get(op)?.StagingOnly ?? false),
                SourceTool = source,
                ElementName = elementName,
            });
        }
        RaiseChanged();
        return true;
    }

    public void AddManualStep(string op, string description, Dictionary<string, string?>? args = null, bool untested = false)
    {
        lock (_gate)
        {
            if (State is not (TeachState.Recording or TeachState.Paused or TeachState.Finished))
                throw new InvalidOperationException("No active teach session.");
            if (!SkillOpMap.IsKnownOp(op)) throw new ArgumentException($"Unknown op '{op}'");
            _steps.Add(new TeachStep
            {
                Index = _steps.Count + 1,
                Op = op,
                Description = description,
                Args = args ?? new Dictionary<string, string?>(StringComparer.Ordinal),
                UntestedDesktop = untested || (SkillOpMap.Get(op)?.StagingOnly ?? false),
            });
        }
        RaiseChanged();
    }

    public bool RemoveStep(int index)
    {
        lock (_gate)
        {
            var step = _steps.FirstOrDefault(s => s.Index == index);
            if (step == null) return false;
            step.Removed = true;
        }
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Soft-undo for teach demos (e.g. Ctrl+Z): marks the last live user/agent step removed
    /// instead of recording the undo as its own step.
    /// </summary>
    public bool TryUndoLastStep()
    {
        lock (_gate)
        {
            if (State != TeachState.Recording) return false;
            var last = _steps.LastOrDefault(s => !s.Removed);
            if (last == null) return false;
            last.Removed = true;
        }
        RaiseChanged();
        return true;
    }

    public bool ReorderStep(int index, int newIndex)
    {
        lock (_gate)
        {
            var ordered = _steps.Where(s => !s.Removed).OrderBy(s => s.Index).ToList();
            var step = ordered.FirstOrDefault(s => s.Index == index);
            if (step == null) return false;
            ordered.Remove(step);
            newIndex = Math.Clamp(newIndex, 1, ordered.Count + 1);
            ordered.Insert(newIndex - 1, step);
            for (var i = 0; i < ordered.Count; i++) ordered[i].Index = i + 1;
            return true;
        }
    }

    public SkillCompiler.CompileResult FinishAndCompile(SkillCompiler compiler)
    {
        SkillCompiler.CompileResult result;
        lock (_gate)
        {
            if (State is TeachState.Idle)
                return new SkillCompiler.CompileResult(false, null, Array.Empty<string>(), new[] { "no active teach session" });
            State = TeachState.Finished;
            result = compiler.Compile(new SkillCompiler.CompileRequest(
                Purpose: TaskDescription,
                Name: Truncate(TaskDescription, 50),
                Application: Application,
                TeachSteps: _steps.Select(Clone).ToList(),
                Aliases: new[] { TaskDescription }));
        }
        RaiseChanged();
        return result;
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(this, EventArgs.Empty); }
        catch { /* listeners must not break teach */ }
    }

    private bool IsAuthorized(string? process)
    {
        if (_authorizedProcesses.Count == 0) return false;
        var name = StripExe(process ?? "");
        if (name.Length == 0) return false;
        return _authorizedProcesses.Contains(name);
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static bool LooksLikeSecret(string text) =>
        text.Length >= 8 && !text.Contains(' ') && RegexLooksSecret(text);

    private static bool RegexLooksSecret(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^(?=.*[A-Za-z])(?=.*\d).{8,}$");

    private static bool LooksLikePasswordField(string? context) =>
        context != null && context.Contains("password", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string?> ExtractArgs(string tool, JsonElement args)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        void Take(string name)
        {
            var v = ReadString(args, name);
            if (v != null) result[name] = ExperienceSanitizer.SanitizeNotes(v, 120);
        }
        switch (tool)
        {
            case "focus_window": Take("title"); break;
            case "type_text": Take("text"); break;
            case "press_keys": Take("keys"); break;
            case "wait": Take("seconds"); break;
            case "ui_elements": Take("window_title"); Take("filter"); Take("max"); break;
            case "click": Take("x"); Take("y"); Take("button"); Take("clicks"); break;
            case "launch": Take("target"); Take("arguments"); break;
            case "scroll": Take("direction"); Take("amount"); Take("x"); Take("y"); break;
            case "zoom": Take("x"); Take("y"); Take("width"); Take("height"); break;
        }
        return result;
    }

    private static string? ReadString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;
        if (!args.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    private static string Describe(string tool, Dictionary<string, string?> args, string? element)
    {
        if (!string.IsNullOrWhiteSpace(element)) return $"{tool} → element '{element}'";
        if (args.TryGetValue("title", out var t) && !string.IsNullOrWhiteSpace(t)) return $"{tool} '{t}'";
        return tool;
    }

    private static TeachStep Clone(TeachStep s) => new()
    {
        Index = s.Index,
        Op = s.Op,
        Description = s.Description,
        Args = new Dictionary<string, string?>(s.Args, StringComparer.Ordinal),
        UntestedDesktop = s.UntestedDesktop,
        Removed = s.Removed,
        SourceTool = s.SourceTool,
        ElementName = s.ElementName,
    };

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].Trim() + "…";
}

internal static class SkillCompilerToolMap
{
    public static bool TryMap(string tool, out string op, out bool staging)
    {
        op = "";
        staging = false;
        var map = tool switch
        {
            "list_windows" => ("list_windows", false),
            "focus_window" => ("focus_window", false),
            "ui_elements" => ("observe_a11y", false),
            "screenshot" => ("screenshot_full", false),
            "zoom" => ("screenshot_crop", false),
            "press_keys" => ("keyboard", false),
            "type_text" => ("ui_type", false),
            "wait" => ("wait", false),
            "scroll" => ("scroll", false),
            "move_mouse" => ("move_mouse", false),
            "get_clipboard" => ("get_clipboard", false),
            "click" => ("ui_click", true),
            "drag" => ("drag", true),
            "launch" => ("launch", true),
            "set_clipboard" => ("set_clipboard", true),
            _ => default((string, bool)?),
        };
        if (map == null) return false;
        (op, staging) = map.Value;
        return true;
    }
}
