using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6;
using DeskPilot.Core.P6.Learning;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.P6.Performance;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.P6.Teach;
using DeskPilot.Core.P6.Video;
using DeskPilot.Core.Settings;

namespace DeskPilot.Linux.Tests;

public class P6LearningTests
{
    private static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "deskpilot-p6-learning", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Compiler_builds_candidate_from_tool_calls_never_allows_bulk()
    {
        var calls = new[]
        {
            new ExperienceToolCall { Name = "list_windows", Result = "success", Notes = "ok" },
            new ExperienceToolCall { Name = "focus_window", Result = "success", Notes = "title=Notepad" },
            new ExperienceToolCall { Name = "type_text", Result = "success", Notes = "Type 'hello'" },
            new ExperienceToolCall { Name = "click", Result = "fail", Notes = "miss" }, // dropped
        };
        var result = new SkillCompiler().Compile(new SkillCompiler.CompileRequest(
            Purpose: "Type into Notepad",
            Application: "other",
            ToolCalls: calls,
            ProvenanceExperienceId: "exp_demo"));

        Assert.True(result.Ok);
        Assert.NotNull(result.Skill);
        Assert.Equal("candidate", result.Skill!.Status);
        Assert.False(result.Skill.AllowsBulk);
        Assert.Contains(result.Skill.Workflow, s => s.Op == "list_windows");
        Assert.Contains(result.Skill.Workflow, s => s.Op == "focus_window");
        Assert.DoesNotContain(result.Skill.Workflow, s => s.Op == "ui_click"); // failed click dropped
        Assert.Contains(result.Skill.Workflow, s => s.Op == "ui_type");
        Assert.Empty(SkillValidator.Validate(result.Skill));
    }

    [Fact]
    public void Teach_session_skips_secrets_and_compiles_candidate()
    {
        var teach = new TeachSession();
        teach.Start("Rename activity demo", "P6_Professional", new[] { "PM", "notepad" });

        using var ok = JsonDocument.Parse("""{"title":"Notepad"}""");
        Assert.True(teach.TryRecordTool("focus_window", ok.RootElement, "ok", null));

        using var secret = JsonDocument.Parse("""{"text":"SecretPass1"}""");
        Assert.False(teach.TryRecordTool("type_text", secret.RootElement, "ok", null));

        using var type = JsonDocument.Parse("""{"text":"hello world"}""");
        Assert.True(teach.TryRecordTool("type_text", type.RootElement, "ok", null));

        // Unauthorized process when known → reject
        using var click = JsonDocument.Parse("""{"x":1,"y":2}""");
        Assert.False(teach.TryRecordTool("click", click.RootElement, "ok", "chrome"));

        var compiled = teach.FinishAndCompile(new SkillCompiler());
        Assert.True(compiled.Ok);
        Assert.Equal("candidate", compiled.Skill!.Status);
        Assert.False(compiled.Skill.AllowsBulk);
        Assert.Contains(compiled.Skill.KnownLimitations, l => l.Contains("Candidate", StringComparison.OrdinalIgnoreCase) || l.Contains("bulk", StringComparison.OrdinalIgnoreCase) || l.Contains("provenance"));
    }

    [Fact]
    public void Demo_cleaner_detects_clipboard_demo_even_when_keys_are_parameterized()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.candidate.param_keys",
            Name = "param keys",
            Purpose = "update activity name",
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "medium",
            SchemaVersion = DeskPilot.Core.P6.Models.P6Schema.Version,
            Inputs =
            {
                new SkillInput { Name = "keys_1", Type = "string", Required = true },
                new SkillInput { Name = "keys_2", Type = "string", Required = true },
            },
            Workflow =
            {
                new SkillStep { Step = 1, Op = "ui_click", UntestedDesktop = true, Description = "click", Args = { ["element"] = "A", ["x"] = "1", ["y"] = "2" } },
                new SkillStep { Step = 2, Op = "keyboard", Description = "press ctrl+c", Args = { ["keys"] = "{{keys_1}}" } },
                new SkillStep { Step = 3, Op = "keyboard", Description = "press Backspace", Args = { ["keys"] = "{{keys_2}}" } },
                new SkillStep { Step = 4, Op = "keyboard", Description = "press Backspace", Args = { ["keys"] = "{{keys_2}}" } },
                new SkillStep { Step = 5, Op = "ui_click", UntestedDesktop = true, Description = "click", Args = { ["element"] = "B" } },
                new SkillStep { Step = 6, Op = "keyboard", Description = "press ctrl+v", Args = { ["keys"] = "{{keys_1}}" } },
                new SkillStep { Step = 7, Op = "ui_click", UntestedDesktop = true, Description = "click", Args = { ["element"] = "C" } },
            },
        };
        var cleaned = SkillDemoCleaner.Clean(skill);
        Assert.True(cleaned.Changed);
        Assert.DoesNotContain(cleaned.Skill.Workflow, s => s.Op == "ui_click");
        Assert.DoesNotContain(cleaned.Skill.Inputs, i => i.Name.StartsWith("keys_", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cleaned.Skill.Inputs, i => i.Name == "new_name");
    }

    [Fact]
    public void Demo_cleaner_collapses_clipboard_rewrite_and_clears_staging_flags()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.candidate.update_activity_name_to_new_format.d79eb638",
            Name = "update activity name to new format",
            Purpose = "update activity name to new format",
            Application = "P6_Professional",
            Status = "candidate",
            RiskLevel = "medium",
            Workflow =
            {
                new SkillStep
                {
                    Step = 1, Op = "ui_click", UntestedDesktop = true,
                    Description = "click left 'L1 - Garage'",
                    Args = { ["element"] = "L1 - Garage - FB Comp: Commence installation", ["x"] = "10", ["y"] = "20" },
                },
                new SkillStep { Step = 2, Op = "keyboard", Args = { ["keys"] = "ctrl+c" }, Description = "copy" },
                new SkillStep { Step = 3, Op = "keyboard", Args = { ["keys"] = "Backspace" }, Description = "bs" },
                new SkillStep { Step = 4, Op = "keyboard", Args = { ["keys"] = "Backspace" }, Description = "bs" },
                new SkillStep
                {
                    Step = 5, Op = "ui_click", UntestedDesktop = true,
                    Description = "click",
                    Args = { ["element"] = "Commence installation" },
                },
                new SkillStep { Step = 6, Op = "keyboard", Args = { ["keys"] = "ctrl+v" }, Description = "paste" },
                new SkillStep
                {
                    Step = 7, Op = "ui_click", UntestedDesktop = true,
                    Description = "raw",
                    Args = { ["x"] = "197", ["y"] = "-638" },
                },
                new SkillStep { Step = 8, Op = "report", Description = "done", Args = { ["message"] = "ok" } },
            },
        };

        var cleaned = SkillDemoCleaner.Clean(skill);
        Assert.True(cleaned.Changed);
        Assert.DoesNotContain(cleaned.Skill.Workflow, s => s.Op == "ui_click");
        Assert.Contains(cleaned.Skill.Workflow, s => s.Op == "focus_window" && !s.UntestedDesktop);
        Assert.Contains(cleaned.Skill.Workflow, s => s.Op == "ui_type" &&
            s.Args.TryGetValue("text", out var t) && t == "{{new_name}}");
        Assert.Contains(cleaned.Skill.Inputs, i => i.Name == "new_name" && i.Required);
        Assert.Contains(cleaned.Skill.Inputs, i => i.Name == "window_title");

        // Healed path must plan under default safety (staging off).
        var plan = new SkillRunner().Plan(cleaned.Skill, new Dictionary<string, string?>
        {
            ["window_title"] = "Primavera P6",
            ["activity_name"] = "old",
            ["new_name"] = "Commence Installation - Garage - F&B Comp L1",
        }, new SkillRunner.RunOptions(AllowStagingOps: false));
        Assert.True(plan.Accepted, string.Join("; ", plan.Errors));
    }

    [Fact]
    public void Ai_refiner_parses_fenced_skill_json()
    {
        var json = """
            ```json
            {"skill_id":"skill.candidate.ai.demo","name":"Demo","purpose":"Rename activity","application":"P6_Professional","status":"candidate","workflow":[{"step":1,"op":"focus_window","description":"Focus P6","args":{"title":"{{window_title}}"}},{"step":2,"op":"ui_type","description":"Type name","args":{"text":"{{activity_name}}"}}],"inputs":[{"name":"window_title","type":"string","required":true},{"name":"activity_name","type":"string","required":true}],"allows_bulk":false}
            ```
            """;
        Assert.True(SkillAiRefiner.TryParseSkill(json, out var skill, out var err), err);
        Assert.NotNull(skill);
        Assert.Equal(2, skill!.Workflow.Count);
        Assert.Contains(skill.Inputs, i => i.Name == "activity_name");
    }

    [Fact]
    public void Compiler_cleans_teach_undo_duplicates_and_merges_typing()
    {
        var teach = new TeachSession();
        teach.Start("Clean demo", "other", new[] { "notepad" });
        Assert.True(teach.TryRecordUserAction("ui_click", "bad click", new Dictionary<string, string?> { ["x"] = "1", ["y"] = "1", ["element"] = "Wrong" }, "notepad", untested: true, elementName: "Wrong"));
        Assert.True(teach.TryRecordUserAction("keyboard", "press ctrl+z", new Dictionary<string, string?> { ["keys"] = "ctrl+z" }, "notepad"));
        Assert.True(teach.TryRecordUserAction("ui_click", "good click", new Dictionary<string, string?> { ["x"] = "5", ["y"] = "5", ["element"] = "OK" }, "notepad", untested: true, elementName: "OK"));
        Assert.True(teach.TryRecordUserAction("ui_click", "dup", new Dictionary<string, string?> { ["x"] = "5", ["y"] = "5", ["element"] = "OK" }, "notepad", untested: true, elementName: "OK"));
        Assert.True(teach.TryRecordUserAction("ui_type", "type a", new Dictionary<string, string?> { ["text"] = "hel" }, "notepad"));
        Assert.True(teach.TryRecordUserAction("ui_type", "type b", new Dictionary<string, string?> { ["text"] = "lo" }, "notepad"));

        var compiled = teach.FinishAndCompile(new SkillCompiler());
        Assert.True(compiled.Ok, string.Join("; ", compiled.Errors));
        var clicks = compiled.Skill!.Workflow.Where(s => s.Op == "ui_click").ToList();
        Assert.Single(clicks);
        // element may be parameterized to {{element_N}}
        Assert.Contains("element", clicks[0].Args.Keys);
        Assert.Single(compiled.Skill.Workflow.Where(s => s.Op == "ui_type"));
        Assert.DoesNotContain(compiled.Skill.Workflow, s =>
            s.Op == "keyboard" && string.Equals(s.Args.GetValueOrDefault("keys"), "ctrl+z", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(compiled.Warnings, w => w.Contains("undo", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(compiled.Warnings, w => w.Contains("Merged", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(compiled.Warnings, w => w.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Teach_user_action_records_authorized_clicks_and_skips_password()
    {
        var teach = new TeachSession();
        teach.Start("Click filter", "P6_Professional", new[] { "PM" });

        Assert.True(teach.TryRecordUserAction(
            "ui_click",
            "click left 'Filters'",
            new Dictionary<string, string?> { ["x"] = "10", ["y"] = "20", ["button"] = "left" },
            processName: "PM",
            untested: true,
            elementName: "Filters"));

        Assert.False(teach.TryRecordUserAction(
            "ui_type",
            "type secret",
            new Dictionary<string, string?> { ["text"] = "SecretPass1" },
            processName: "PM"));

        Assert.False(teach.TryRecordUserAction(
            "ui_click",
            "click elsewhere",
            new Dictionary<string, string?> { ["x"] = "1", ["y"] = "2" },
            processName: "chrome"));

        Assert.False(teach.TryRecordUserAction(
            "ui_click",
            "pwd field",
            new Dictionary<string, string?> { ["x"] = "1", ["y"] = "2" },
            processName: "PM",
            passwordContext: true));

        Assert.Equal(1, teach.LiveStepCount);
        var compiled = teach.FinishAndCompile(new SkillCompiler());
        Assert.True(compiled.Ok);
        Assert.Contains(compiled.Skill!.Workflow, s => s.Op == "ui_click");
    }

    [Fact]
    public async Task Correction_recorder_stores_user_preference()
    {
        var db = Path.Combine(TempDir(), "memory.db");
        await using var store = new SqliteMemoryStore(db);
        await store.EnsureCreatedAsync();
        var corr = new CorrectionRecorder(store);
        var record = await corr.RecordAsync(new CorrectionRecorder.CorrectionInput(
            OriginalInterpretation: "open filter dialog",
            OriginalAction: "clicked wrong button",
            UserCorrection: "Use Filters > New Filter menu",
            Application: "P6_Professional"));

        Assert.Equal("user_preference", record.Confidence);
        Assert.Equal("user_corrections", record.FailureCategory);
        var loaded = await store.GetExperienceAsync(record.ExperienceId);
        Assert.NotNull(loaded);
        Assert.Contains("CORRECTION", loaded!.Intent);
    }

    [Fact]
    public void Video_scaffold_requires_authorization_and_does_not_download()
    {
        var root = Path.Combine(TempDir(), "video");
        var scaffold = new VideoLearningScaffold(root);
        Assert.Throws<InvalidOperationException>(() => scaffold.Register("demo", authorizedByUser: false));
        var job = scaffold.Register("demo tutorial", authorizedByUser: true, provenanceNotes: "local only");
        Assert.Equal(nameof(VideoLearningScaffold.Stage.AwaitingMedia), job.Stage);
        Assert.Contains(job.Notes, n => n.Contains("No remote download", StringComparison.OrdinalIgnoreCase) || n.Contains("Modular pipeline", StringComparison.OrdinalIgnoreCase));
        Assert.Single(scaffold.List());
    }

    [Fact]
    public void Performance_store_rejects_unmeasured_samples()
    {
        var path = Path.Combine(TempDir(), "perf.json");
        var store = new PerformanceMetricsStore(path);
        Assert.Throws<ArgumentException>(() => store.Record(new PerformanceMetricsStore.MetricSample
        {
            Kind = "skill_run",
            Measured = false,
            DurationMs = 1,
        }));
        store.Record(new PerformanceMetricsStore.MetricSample
        {
            Kind = "skill_run",
            SkillId = "skill.desktop.list_windows",
            DurationMs = 12,
            Ops = 2,
            Completed = true,
            Measured = true,
        });
        Assert.Contains("Measured samples", store.Summarize());
    }

    [Fact]
    public async Task Experience_recorder_tracks_mode_skill_and_interventions()
    {
        var db = Path.Combine(TempDir(), "memory.db");
        await using var store = new SqliteMemoryStore(db);
        await store.EnsureCreatedAsync();
        var rec = new ExperienceRecorder(store);
        rec.BeginTask("list windows", mode: "discovery");
        rec.SetSkillContext("skill.desktop.list_windows");
        rec.RecordHumanIntervention("user corrected window title");
        rec.RecordToolCall("list_windows", isError: false, notes: "ok");
        var record = await rec.CompleteAsync(
            new TurnResult(TurnOutcome.Completed, "done", new TurnStats(1, 1, 1, null, TimeSpan.FromMilliseconds(5), "t"), null));

        Assert.Equal("skill:skill.desktop.list_windows", record.AttemptedStrategy);
        Assert.Contains(record.HumanInterventions, h => h.Contains("corrected"));
        Assert.Contains(record.EvidenceRefs, e => e.Contains("skill.desktop.list_windows"));
    }
}
