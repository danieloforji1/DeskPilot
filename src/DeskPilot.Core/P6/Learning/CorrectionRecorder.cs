using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Models;

namespace DeskPilot.Core.P6.Learning;

/// <summary>Records human corrections as high-priority experiential memories for future retrieval.</summary>
public sealed class CorrectionRecorder
{
    private readonly IMemoryStore _store;

    public CorrectionRecorder(IMemoryStore store) => _store = store;

    public sealed record CorrectionInput(
        string OriginalInterpretation,
        string OriginalAction,
        string UserCorrection,
        string? CorrectedApproach = null,
        string? Application = null,
        string? TaskType = null,
        string Classification = "workflow_improvement");

    public async Task<ExperienceRecord> RecordAsync(CorrectionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var intent = ExperienceSanitizer.SanitizeIntent(
            $"CORRECTION ({input.Classification}): was '{input.OriginalInterpretation}' / did '{input.OriginalAction}'; user: {input.UserCorrection}",
            500);
        var lesson = ExperienceSanitizer.SanitizeNotes(
            string.IsNullOrWhiteSpace(input.CorrectedApproach)
                ? input.UserCorrection
                : input.CorrectedApproach,
            300);

        var record = new ExperienceRecord
        {
            ExperienceId = "corr_" + Guid.NewGuid().ToString("N"),
            TaskType = string.IsNullOrWhiteSpace(input.TaskType) ? "user_correction" : input.TaskType!,
            Application = string.IsNullOrWhiteSpace(input.Application) ? "other" : input.Application!,
            Intent = intent,
            Status = "partial_success",
            Confidence = P6Schema.FormatConfidence(MemoryConfidence.UserPreference),
            Scope = "this_environment",
            Lesson = lesson,
            FailureCategory = "user_corrections",
            HumanInterventions = { ExperienceSanitizer.SanitizeNotes(input.UserCorrection, 200)! },
            ObservedOutcome = "User correction recorded; prioritize on future similar tasks.",
            AttemptedStrategy = ExperienceSanitizer.SanitizeNotes(input.OriginalAction, 200),
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            Verification = new ExperienceVerification
            {
                Method = "human_correction",
                Passed = null,
                Independent = true,
            },
            Layer1Touch = false,
        };

        ExperienceRecordValidator.ValidateOrThrow(record);
        await _store.UpsertExperienceAsync(record, ct).ConfigureAwait(false);
        return record;
    }
}
