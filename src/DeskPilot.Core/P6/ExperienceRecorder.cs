using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.Runtime;

namespace DeskPilot.Core.P6;

/// <summary>
/// Captures session/tool events into structured experience records independently of the LLM.
/// Attach via <see cref="RecordingToolHost"/> and turn-end hooks.
/// </summary>
public sealed class ExperienceRecorder
{
    private readonly IMemoryStore _store;
    private readonly object _gate = new();
    private ExperienceSession? _active;

    public ExperienceRecorder(IMemoryStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public ExperienceSession? Active
    {
        get { lock (_gate) return _active; }
    }

    public ExperienceSession BeginTask(string userMessage, string? application = null, string? taskType = null, string? environmentId = null)
    {
        var session = new ExperienceSession
        {
            ExperienceId = "exp_" + Guid.NewGuid().ToString("N"),
            Intent = ExperienceSanitizer.SanitizeIntent(userMessage),
            Application = application ?? MemoryRetriever.InferApplication(userMessage),
            TaskType = taskType ?? MemoryRetriever.InferTaskType(userMessage),
            EnvironmentId = environmentId,
            StartedUtc = DateTimeOffset.UtcNow,
        };
        lock (_gate) _active = session;
        return session;
    }

    public void RecordToolCall(string name, bool isError, string? notes = null, bool blocked = false)
    {
        lock (_gate)
        {
            if (_active == null) return;
            var result = blocked ? "blocked" : isError ? "fail" : "success";
            _active.ToolCalls.Add(new ExperienceToolCall
            {
                Name = name,
                Result = result,
                Notes = ExperienceSanitizer.SanitizeNotes(notes, 160),
            });
        }
    }

    public async Task<ExperienceRecord> CompleteAsync(TurnResult turn, bool userRequestedStop = false, CancellationToken ct = default)
    {
        ExperienceSession session;
        lock (_gate)
        {
            session = _active ?? new ExperienceSession
            {
                ExperienceId = "exp_" + Guid.NewGuid().ToString("N"),
                Intent = "(unscoped)",
                Application = "other",
                TaskType = "general",
                StartedUtc = DateTimeOffset.UtcNow,
            };
            _active = null;
        }

        var classification = OutcomeClassifier.Classify(turn, session.ToolCalls, userRequestedStop);
        // Guard: never allow verified_success without independent verification evidence.
        if (classification.Status == ExperienceStatus.VerifiedSuccess && !classification.IndependentEvidence)
            classification = new OutcomeClassifier.Classification(
                ExperienceStatus.OutcomeUncertain, null,
                "Refusing verified_success without independent evidence.", false);

        var elapsed = (int)Math.Max(0, (DateTimeOffset.UtcNow - session.StartedUtc).TotalMilliseconds);
        var record = new ExperienceRecord
        {
            ExperienceId = session.ExperienceId,
            TaskType = session.TaskType,
            Application = session.Application,
            EnvironmentId = session.EnvironmentId,
            Intent = session.Intent,
            ToolCalls = session.ToolCalls.ToList(),
            Status = P6Schema.FormatStatus(classification.Status),
            FailureCategory = classification.FailureCategory,
            ObservedOutcome = classification.Summary,
            Confidence = classification.IndependentEvidence
                ? P6Schema.FormatConfidence(MemoryConfidence.Verified)
                : P6Schema.FormatConfidence(MemoryConfidence.Unverified),
            Scope = "this_session",
            ModelCalls = null,
            Tokens = new ExperienceTokens
            {
                Input = turn.Stats.InputTokens,
                Output = turn.Stats.OutputTokens,
                Measured = turn.Stats.InputTokens > 0 || turn.Stats.OutputTokens > 0,
            },
            EstimatedApiCost = turn.Stats.CostUsd,
            CostIsEstimated = true,
            ExecutionTimeMs = elapsed,
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            Verification = new ExperienceVerification
            {
                Method = "turn_and_tool_evidence",
                Passed = classification.Status == ExperienceStatus.VerifiedSuccess ? true
                    : classification.Status is ExperienceStatus.Failed or ExperienceStatus.BlockedPermissions ? false
                    : null,
                Independent = classification.IndependentEvidence,
            },
            Lesson = classification.Status is ExperienceStatus.Failed or ExperienceStatus.BlockedPermissions
                ? ExperienceSanitizer.SanitizeNotes(classification.Summary, 200)
                : null,
            Layer1Touch = false,
        };

        // validated_success path is intentionally unreachable here without ApplyVerification.
        ExperienceRecordValidator.ValidateOrThrow(record);
        await _store.UpsertExperienceAsync(record, ct).ConfigureAwait(false);
        return record;
    }

    public sealed class ExperienceSession
    {
        public string ExperienceId { get; init; } = "";
        public string Intent { get; init; } = "";
        public string Application { get; init; } = "other";
        public string TaskType { get; init; } = "general";
        public string? EnvironmentId { get; init; }
        public DateTimeOffset StartedUtc { get; init; }
        public List<ExperienceToolCall> ToolCalls { get; } = new();
    }
}

/// <summary>Wraps a tool host to feed the experience recorder on every call.</summary>
public sealed class RecordingToolHost : IToolHost
{
    private readonly IToolHost _inner;
    private readonly Func<ExperienceRecorder?> _recorder;
    private readonly Func<bool> _enabled;

    public RecordingToolHost(IToolHost inner, Func<ExperienceRecorder?> recorder, Func<bool> enabled)
    {
        _inner = inner;
        _recorder = recorder;
        _enabled = enabled;
    }

    public IReadOnlyList<ToolSpec> GetTools() => _inner.GetTools();

    public async Task<ToolResult> ExecuteAsync(string name, System.Text.Json.JsonElement arguments, CancellationToken ct)
    {
        var result = await _inner.ExecuteAsync(name, arguments, ct).ConfigureAwait(false);
        var recorder = _recorder();
        if (_enabled() && recorder != null)
        {
            bool blocked = result.IsError && (result.Text?.Contains("denied", StringComparison.OrdinalIgnoreCase) == true
                || result.Text?.Contains("approval", StringComparison.OrdinalIgnoreCase) == true
                || result.Text?.StartsWith("BLOCKED:", StringComparison.OrdinalIgnoreCase) == true);
            recorder.RecordToolCall(name, result.IsError, Clip(result.Text), blocked);
        }
        return result;
    }

    private static string? Clip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return text.Length <= 160 ? text : text[..160];
    }
}
