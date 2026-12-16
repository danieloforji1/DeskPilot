using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.P6.Safety;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;

namespace DeskPilot.Tests.P6;

public class P6MemoryAndRecorderTests
{
    private static string TempDb()
    {
        var path = Path.Combine(Path.GetTempPath(), "deskpilot-p6-tests", Guid.NewGuid().ToString("N"), "memory.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    [Fact]
    public async Task Sqlite_store_roundtrips_and_searches_with_fts()
    {
        var db = TempDb();
        await using var store = new SqliteMemoryStore(db);
        await store.EnsureCreatedAsync();
        Assert.Equal(1, store.SchemaVersion);

        var record = new ExperienceRecord
        {
            ExperienceId = "exp_test1",
            TaskType = "p6_filter",
            Application = "P6_Professional",
            Intent = "Create an activity filter for critical path",
            Status = "failed",
            FailureCategory = "incorrect_ui_element_selection",
            Confidence = "unverified",
            Lesson = "Prefer ui_elements over guessing filter dialog coordinates",
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            ToolCalls =
            {
                new ExperienceToolCall { Name = "click", Result = "fail", Notes = "missed dialog" },
            },
        };
        await store.UpsertExperienceAsync(record);

        var loaded = await store.GetExperienceAsync("exp_test1");
        Assert.NotNull(loaded);
        Assert.Equal("p6_filter", loaded!.TaskType);
        Assert.Equal("failed", loaded.Status);

        var hits = await store.SearchAsync(new MemoryQuery
        {
            Text = "critical filter",
            Application = "P6_Professional",
            Limit = 5,
        });
        Assert.Contains(hits, h => h.ExperienceId == "exp_test1");
        Assert.Contains(hits, h => h.Lesson != null && h.Lesson.Contains("ui_elements"));
    }

    [Fact]
    public void Validator_rejects_verified_success_without_independent_evidence()
    {
        var record = new ExperienceRecord
        {
            ExperienceId = "exp_bad",
            TaskType = "general",
            Application = "other",
            Intent = "do something",
            Status = "verified_success",
            Confidence = "verified",
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            Verification = new ExperienceVerification { Passed = true, Independent = false },
        };
        var errors = ExperienceRecordValidator.Validate(record);
        Assert.Contains(errors, e => e.Contains("independent", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Outcome_classifier_never_promotes_uncertain_to_success()
    {
        var turn = new TurnResult(TurnOutcome.Completed, "done", new TurnStats(10, 5, 2, null, TimeSpan.FromSeconds(1), "test"), null);
        var tools = new[]
        {
            new ExperienceToolCall { Name = "click", Result = "success" },
        };
        var c = OutcomeClassifier.Classify(turn, tools, userRequestedStop: false);
        Assert.Equal(ExperienceStatus.OutcomeUncertain, c.Status);
        Assert.False(P6Schema.IsSuccess(c.Status) && c.Status == ExperienceStatus.VerifiedSuccess);
        Assert.NotEqual(ExperienceStatus.VerifiedSuccess, c.Status);
    }

    [Fact]
    public void Outcome_classifier_marks_cancelled_and_blocked()
    {
        var cancelled = OutcomeClassifier.Classify(
            new TurnResult(TurnOutcome.Cancelled, null, new TurnStats(0, 0, 0, null, TimeSpan.Zero, null), null),
            Array.Empty<ExperienceToolCall>(), userRequestedStop: true);
        Assert.Equal(ExperienceStatus.UserCancelled, cancelled.Status);

        var blocked = OutcomeClassifier.Classify(
            new TurnResult(TurnOutcome.Completed, "ok", new TurnStats(0, 0, 1, null, TimeSpan.Zero, null), null),
            new[] { new ExperienceToolCall { Name = "click", Result = "blocked" } },
            userRequestedStop: false);
        Assert.Equal(ExperienceStatus.BlockedPermissions, blocked.Status);
    }

    [Fact]
    public async Task Recorder_persists_sanitized_experience_on_complete()
    {
        var db = TempDb();
        await using var store = new SqliteMemoryStore(db);
        var recorder = new ExperienceRecorder(store);
        recorder.BeginTask("Update finish date using password: hunter2 and key sk-abc123456789");
        recorder.RecordToolCall("type_text", isError: false, notes: "typed");
        recorder.RecordToolCall("click", isError: true, notes: "denied by guard", blocked: true);

        var record = await recorder.CompleteAsync(
            new TurnResult(TurnOutcome.Completed, "partial", new TurnStats(1, 1, 2, 0.01, TimeSpan.FromMilliseconds(50), "m"), null));

        Assert.DoesNotContain("hunter2", record.Intent);
        Assert.DoesNotContain("sk-abc", record.Intent);
        Assert.Equal("blocked_permissions", record.Status);
        Assert.False(record.Layer1Touch);

        var hits = await store.SearchAsync(new MemoryQuery { Text = "finish date", Limit = 3 });
        Assert.NotEmpty(hits);
    }

    [Fact]
    public void Sanitizer_redacts_secrets()
    {
        var s = ExperienceSanitizer.SanitizeIntent("use api_key: supersecret and Bearer eyJhbGciOiJIUzI1NiJ9.abc");
        Assert.DoesNotContain("supersecret", s);
        Assert.Contains("[redacted]", s);
    }

    [Fact]
    public void Memory_retriever_formats_compact_prompt_block()
    {
        var text = MemoryRetriever.FormatForPrompt(new[]
        {
            new MemoryHit
            {
                ExperienceId = "e1",
                TaskType = "p6_filter",
                Status = "failed",
                Intent = "make filter",
                Lesson = "use keyboard",
                Confidence = "unverified",
                Timestamp = "2026-01-01T00:00:00Z",
            },
        });
        Assert.Contains("Retrieved experiential memory", text);
        Assert.Contains("use keyboard", text);
        Assert.Contains("untrusted", text);
    }

    [Fact]
    public async Task Mutation_gate_blocks_without_confirmation_ui()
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
        var gate = new P6MutationGate(() => settings, confirmation: null);
        gate.BeginTask("t1");
        using var doc = System.Text.Json.JsonDocument.Parse("""{"x":1,"y":2}""");
        var verdict = await gate.CheckAsync("click", doc.RootElement, "Click", CancellationToken.None);
        Assert.Equal(SafetyDecision.Deny, verdict.Decision);
        Assert.Contains("BLOCKED", verdict.Reason);
    }

    [Fact]
    public async Task Mutation_gate_allows_observe_tools()
    {
        var settings = new AppSettings { P6Agent = new P6AgentSettings { Enabled = true } };
        var gate = new P6MutationGate(() => settings, confirmation: null);
        using var doc = System.Text.Json.JsonDocument.Parse("{}");
        var verdict = await gate.CheckAsync("screenshot", doc.RootElement, "Shot", CancellationToken.None);
        Assert.Equal(SafetyDecision.Allow, verdict.Decision);
    }

    [Fact]
    public void Mutation_gate_disabled_when_p6_off()
    {
        var settings = new AppSettings { P6Agent = new P6AgentSettings { Enabled = false } };
        var gate = new P6MutationGate(() => settings, confirmation: null);
        Assert.False(gate.IsHighImpact("screenshot", default));
    }

    [Fact]
    public void Skill_validator_and_plan_blocks_staging_by_default()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.p6.open_filter_dialog",
            Name = "Open filter dialog",
            Purpose = "Open the P6 filters dialog",
            Aliases = { "open filter dialog" },
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "low",
            Version = "0.1.0",
            Inputs = { new SkillInput { Name = "project_id", Type = "project_id", Required = true } },
            Preconditions = { "P6 focused" },
            Postconditions = { "Filter dialog visible" },
            Verification = { "ui_elements contains Filter" },
            Workflow =
            {
                new SkillStep { Step = 1, Op = "observe_a11y", Description = "Read UI tree" },
                new SkillStep { Step = 2, Op = "ui_click", Description = "Click Filters", UntestedDesktop = true },
                new SkillStep { Step = 3, Op = "checkpoint", Description = "Confirm dialog" },
            },
        };

        Assert.Empty(SkillValidator.Validate(skill));
        var runner = new SkillRunner();
        var blocked = runner.Plan(skill, new Dictionary<string, string?> { ["project_id"] = "PRJ1" });
        Assert.False(blocked.Accepted);
        Assert.Contains(blocked.Errors, e => e.Contains("staging", StringComparison.OrdinalIgnoreCase));

        var plan = runner.Plan(skill, new Dictionary<string, string?> { ["project_id"] = "PRJ1" },
            new SkillRunner.RunOptions(AllowStagingOps: true));
        Assert.True(plan.Accepted);
        Assert.Contains(plan.Plan!.Steps, s => s.DeskPilotTool == "ui_elements");
        Assert.Contains(plan.Plan!.Warnings, w => w.Contains("staging", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Skill_rejects_unknown_ops_and_unmarked_staging()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.bad",
            Name = "Bad",
            Purpose = "x",
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "low",
            Version = "0.0.1",
            Inputs = { },
            Preconditions = { },
            Postconditions = { },
            Verification = { },
            Workflow =
            {
                new SkillStep { Step = 1, Op = "ui_click", Description = "click", UntestedDesktop = false },
                new SkillStep { Step = 2, Op = "teleport", Description = "nope" },
            },
        };
        var errors = SkillValidator.Validate(skill);
        Assert.Contains(errors, e => e.Contains("untested_desktop"));
        Assert.Contains(errors, e => e.Contains("unknown op"));
    }

    [Fact]
    public void Vault_locator_detects_p6_vault()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-p6-vault-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "INDEX.md"), "# index");
        File.WriteAllText(Path.Combine(root, "AGENT_SYSTEM_PROMPT.md"), "# prompt");
        Assert.True(P6VaultLocator.LooksLikeP6Vault(root));

        var settings = new AppSettings
        {
            P6Agent = new P6AgentSettings { Enabled = true, VaultPath = root, UseVaultSystemPrompt = true },
        };
        Assert.True(P6VaultLocator.TryResolve(settings, out var resolved, out _));
        Assert.Equal(Path.GetFullPath(root), resolved);
        Assert.Contains("prompt", P6VaultLocator.LoadSystemPrompt(root)!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Skill_op_map_covers_schema_ops()
    {
        foreach (var op in new[]
                 {
                     "observe_a11y", "observe_ui", "screenshot_crop", "screenshot_full", "keyboard",
                     "ui_click", "ui_type", "excel_read", "excel_write", "vault_read", "validate",
                     "checkpoint", "propose", "apply", "report",
                 })
        {
            Assert.True(SkillOpMap.IsKnownOp(op), op);
        }
    }
}
