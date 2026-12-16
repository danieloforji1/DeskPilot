using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Safety;

/// <summary>
/// Tool-boundary safety gate for high-impact P6/Excel mutations. Requires scoped approval;
/// never replays an old approval for a new task. Feature-flagged via P6AgentSettings.
/// </summary>
public sealed class P6MutationGate
{
    private static readonly HashSet<string> ObserveOnly = new(StringComparer.Ordinal)
    {
        "screenshot", "zoom", "wait", "list_windows", "ui_elements",
        "get_clipboard", "vault_search", "vault_read", "vault_list",
        "memory_search", "memory_get",
    };

    private static readonly HashSet<string> HighImpactTools = new(StringComparer.Ordinal)
    {
        "click", "drag", "type_text", "press_keys", "set_clipboard",
        "launch", "run_command", "vault_append",
    };

    private static readonly HashSet<string> CriticalKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "delete", "backspace", "enter", "alt+f4", "ctrl+s", "ctrl+shift+s",
    };

    private readonly Func<AppSettings> _settings;
    private readonly IUserConfirmation? _confirmation;
    private readonly object _gate = new();
    private string? _taskApprovalId;
    private string? _approvedScopeFingerprint;
    private bool _allowAllRemainingThisTask;

    public P6MutationGate(Func<AppSettings> settings, IUserConfirmation? confirmation)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _confirmation = confirmation;
    }

    public void BeginTask(string taskId)
    {
        lock (_gate)
        {
            // Never replay an old approval across tasks.
            _taskApprovalId = null;
            _approvedScopeFingerprint = null;
            _allowAllRemainingThisTask = false;
        }
    }

    public bool IsHighImpact(string toolName, JsonElement arguments)
    {
        if (ObserveOnly.Contains(toolName)) return false;
        if (!HighImpactTools.Contains(toolName)) return false;
        if (toolName == "press_keys")
        {
            var keys = ReadString(arguments, "keys");
            if (string.IsNullOrWhiteSpace(keys)) return false;
            return CriticalKeys.Contains(keys.Trim()) ||
                   keys.Contains("delete", StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    public async Task<SafetyVerdict> CheckAsync(string toolName, JsonElement arguments, string? summary, CancellationToken ct)
    {
        var p6 = _settings().P6Agent ?? new P6AgentSettings();
        // AutoApproveMutations (Bloqz Pilot default) skips permission waits; SafetyGuard still runs upstream.
        if (!p6.Enabled || p6.AutoApproveMutations || !p6.RequireScopedApprovalForMutations)
            return SafetyVerdict.Allowed;

        if (!IsHighImpact(toolName, arguments))
            return SafetyVerdict.Allowed;

        var scope = BuildScopeFingerprint(toolName, arguments, summary);
        lock (_gate)
        {
            if (_taskApprovalId != null &&
                (_allowAllRemainingThisTask ||
                 string.Equals(_approvedScopeFingerprint, scope, StringComparison.Ordinal)))
                return SafetyVerdict.Allowed;
        }

        if (_confirmation == null)
        {
            return SafetyVerdict.Denied(
                "BLOCKED: P6 high-impact mutation requires scoped approval, but no confirmation UI is available. " +
                "Ask the user to approve the change with environment, project, and activity scope.");
        }

        var prompt =
            "P6 / Excel high-impact action needs scoped approval.\n\n" +
            $"Action: {summary ?? toolName}\n" +
            $"Tool: {toolName}\n" +
            "Approve only for this task scope. Approval will not carry over to a later task.";

        var action = new ProposedAction(toolName, prompt, ActionRisk.High,
            Text: ReadString(arguments, "text"),
            Command: ReadString(arguments, "command") ?? ReadString(arguments, "arguments"),
            LaunchTarget: ReadString(arguments, "target"));

        var choice = await _confirmation.ConfirmAsync(action, ct).ConfigureAwait(false);
        if (choice == ConfirmationChoice.Deny)
        {
            return SafetyVerdict.Denied(
                "BLOCKED: user declined scoped approval for this high-impact P6/Excel mutation. " +
                "Do not retry the same mutation without a clearer scope and fresh approval.");
        }

        lock (_gate)
        {
            _taskApprovalId = "appr_" + Guid.NewGuid().ToString("N");
            _approvedScopeFingerprint = scope;
            // AllowAllThisTurn covers remaining high-impact actions for this task only — never across tasks.
            _allowAllRemainingThisTask = choice == ConfirmationChoice.AllowAllThisTurn;
        }

        return SafetyVerdict.Allowed;
    }

    private static string BuildScopeFingerprint(string tool, JsonElement args, string? summary)
    {
        // Coarse fingerprint: tool + key argument fields. Deliberately does not reuse across BeginTask.
        var parts = new[]
        {
            tool,
            ReadString(args, "text"),
            ReadString(args, "keys"),
            ReadString(args, "target"),
            ReadString(args, "command"),
            ReadString(args, "path"),
            summary,
        };
        return string.Join('|', parts.Select(p => (p ?? "").Trim().ToLowerInvariant()));
    }

    private static string? ReadString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;
        if (!args.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }
}

/// <summary>Applies <see cref="P6MutationGate"/> at the tool boundary.</summary>
public sealed class P6MutationGateToolHost : IToolHost
{
    private readonly IToolHost _inner;
    private readonly P6MutationGate _gate;
    private readonly Func<bool> _enabled;

    public P6MutationGateToolHost(IToolHost inner, P6MutationGate gate, Func<bool> enabled)
    {
        _inner = inner;
        _gate = gate;
        _enabled = enabled;
    }

    public IReadOnlyList<ToolSpec> GetTools() => _inner.GetTools();

    public async Task<ToolResult> ExecuteAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        if (_enabled())
        {
            var summary = Runtime.ToolSummaries.Describe(name, arguments);
            var verdict = await _gate.CheckAsync(name, arguments, summary, ct).ConfigureAwait(false);
            if (verdict.Decision == SafetyDecision.Deny)
                return ToolResult.Error(verdict.Reason);
            if (verdict.Decision == SafetyDecision.NeedsConfirmation)
                return ToolResult.Error("BLOCKED: confirmation required — " + verdict.Reason);
        }
        return await _inner.ExecuteAsync(name, arguments, ct).ConfigureAwait(false);
    }
}
