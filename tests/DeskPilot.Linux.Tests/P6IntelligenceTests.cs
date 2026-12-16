using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.P6.Safety;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;

namespace DeskPilot.Linux.Tests;

public class P6IntelligenceTests
{
    private static string TempDb()
    {
        var path = Path.Combine(Path.GetTempPath(), "deskpilot-p6-linux-tests", Guid.NewGuid().ToString("N"), "memory.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    [Fact]
    public async Task Memory_store_and_retrieval_work()
    {
        await using var store = new SqliteMemoryStore(TempDb());
        await store.EnsureCreatedAsync();

        await store.UpsertExperienceAsync(new ExperienceRecord
        {
            ExperienceId = "exp_linux1",
            TaskType = "excel_reconcile",
            Application = "Excel",
            Intent = "Reconcile procurement tracker against P6",
            Status = "outcome_uncertain",
            Confidence = "candidate",
            Lesson = "Confirm workbook sheet before typing",
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        });

        var retriever = new MemoryRetriever(store);
        var hits = await retriever.RetrieveForTaskAsync("reconcile procurement tracker in excel spreadsheet");
        Assert.NotEmpty(hits);
        Assert.Contains("untrusted", MemoryRetriever.FormatForPrompt(hits));
    }

    [Fact]
    public void Outcome_uncertain_is_never_verified_success()
    {
        var c = OutcomeClassifier.Classify(
            new TurnResult(TurnOutcome.Completed, "ok", new TurnStats(0, 0, 1, null, TimeSpan.Zero, null), null),
            new[] { new ExperienceToolCall { Name = "screenshot", Result = "success" } },
            false);
        Assert.Equal(ExperienceStatus.OutcomeUncertain, c.Status);
    }

    [Fact]
    public async Task Mutation_gate_requires_scoped_approval()
    {
        var settings = new AppSettings
        {
            P6Agent = new P6AgentSettings
            {
                Enabled = true,
                AutoApproveMutations = false,
                RequireScopedApprovalForMutations = true,
            },
        };
        var gate = new P6MutationGate(() => settings, null);
        using var doc = System.Text.Json.JsonDocument.Parse("""{"text":"delete"}""");
        var verdict = await gate.CheckAsync("type_text", doc.RootElement, "Type", CancellationToken.None);
        Assert.Equal(SafetyDecision.Deny, verdict.Decision);
    }

    [Fact]
    public void Skill_plan_validates_report_skill()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.demo.report",
            Name = "Report",
            Purpose = "Summarize",
            Aliases = { "summarize now" },
            Application = "both",
            Status = "candidate",
            RiskLevel = "read",
            Version = "0.0.1",
            Inputs = { },
            Preconditions = { },
            Postconditions = { },
            Verification = { "user saw summary" },
            Workflow = { new SkillStep { Step = 1, Op = "report", Description = "Summarize" } },
        };
        Assert.Empty(SkillValidator.Validate(skill));
        var result = new SkillRunner().Plan(skill, new Dictionary<string, string?>());
        Assert.True(result.Accepted);
        Assert.NotNull(result.Plan);
    }
}
