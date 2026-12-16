using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6.Models;

namespace DeskPilot.Core.P6;

/// <summary>
/// Classifies task outcomes from turn/tool evidence. Never promotes uncertain results to success.
/// Tool acknowledgment alone is insufficient for verified_success.
/// </summary>
public static class OutcomeClassifier
{
    public sealed record Classification(
        ExperienceStatus Status,
        string? FailureCategory,
        string Summary,
        bool IndependentEvidence);

    public static Classification Classify(TurnResult result, IReadOnlyList<ExperienceToolCall> toolCalls, bool userRequestedStop)
    {
        if (userRequestedStop || result.Outcome == TurnOutcome.Cancelled)
        {
            return new Classification(ExperienceStatus.UserCancelled, "user_stop",
                "User cancelled or stopped the turn.", IndependentEvidence: true);
        }

        if (result.Outcome == TurnOutcome.StepLimit)
        {
            return new Classification(ExperienceStatus.PartialSuccess, "resource_limit",
                "Step limit reached before independent verification.", IndependentEvidence: false);
        }

        if (HasBlockedPermission(toolCalls, result))
        {
            return new Classification(ExperienceStatus.BlockedPermissions, "permission_restrictions",
                "One or more actions were blocked by permissions or confirmation denial.", IndependentEvidence: true);
        }

        if (result.Outcome == TurnOutcome.Failed || !string.IsNullOrWhiteSpace(result.Error))
        {
            return new Classification(ExperienceStatus.Failed, "failed_tool_execution",
                ExperienceSanitizer.SanitizeNotes(result.Error ?? "Turn failed."), IndependentEvidence: true);
        }

        // Completed turns without independent verification remain uncertain — never verified_success.
        bool anyToolError = toolCalls.Any(t => t.Result is "fail" or "blocked");
        bool anyToolOk = toolCalls.Any(t => t.Result is "success" or "partial");

        if (anyToolError && !anyToolOk)
        {
            return new Classification(ExperienceStatus.Failed, "failed_tool_execution",
                "All recorded tool calls failed or were blocked.", IndependentEvidence: true);
        }

        if (anyToolError && anyToolOk)
        {
            return new Classification(ExperienceStatus.PartialSuccess, null,
                "Some tools succeeded and some failed; outcome not independently verified.", IndependentEvidence: false);
        }

        if (toolCalls.Count == 0)
        {
            // Conversational answer with no desktop actions — still uncertain for scheduling work.
            return new Classification(ExperienceStatus.OutcomeUncertain, null,
                "No tool evidence; cannot independently verify desktop/scheduling outcome.", IndependentEvidence: false);
        }

        return new Classification(ExperienceStatus.OutcomeUncertain, null,
            "Tools returned without error, but no independent verification evidence was recorded.", IndependentEvidence: false);
    }

    /// <summary>
    /// Applies an explicit verification result. Only verified_success when independent evidence passed.
    /// </summary>
    public static Classification ApplyVerification(Classification baseResult, bool? verificationPassed, bool independent)
    {
        if (verificationPassed == true && independent)
        {
            if (baseResult.Status is ExperienceStatus.Failed or ExperienceStatus.BlockedPermissions
                or ExperienceStatus.BlockedEnvironment or ExperienceStatus.UserCancelled
                or ExperienceStatus.AwaitingApproval)
            {
                return baseResult; // do not upgrade hard failures via a contradictory verify flag
            }
            return new Classification(ExperienceStatus.VerifiedSuccess, null,
                "Independent verification passed.", IndependentEvidence: true);
        }

        if (verificationPassed == false)
        {
            return new Classification(ExperienceStatus.Failed, "verification_failures",
                "Independent verification failed.", IndependentEvidence: independent);
        }

        // Uncertain verification must never become success.
        if (P6Schema.IsSuccess(baseResult.Status) && baseResult.Status == ExperienceStatus.VerifiedSuccess)
            return new Classification(ExperienceStatus.OutcomeUncertain, null,
                "Verification uncertain; demoting verified_success.", IndependentEvidence: false);

        return baseResult;
    }

    private static bool HasBlockedPermission(IReadOnlyList<ExperienceToolCall> toolCalls, TurnResult result)
    {
        if (toolCalls.Any(t => t.Result == "blocked")) return true;
        var err = result.Error ?? "";
        var text = result.FinalText ?? "";
        return err.Contains("denied", StringComparison.OrdinalIgnoreCase)
            || err.Contains("permission", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Administrator mode", StringComparison.OrdinalIgnoreCase);
    }
}
