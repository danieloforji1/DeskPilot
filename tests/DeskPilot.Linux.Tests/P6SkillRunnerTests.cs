using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Runtime;

namespace DeskPilot.Linux.Tests;

public class P6SkillRunnerTests
{
    private sealed class FakeTools : IToolHost
    {
        public List<(string Name, string Args)> Calls { get; } = new();
        public Func<string, JsonElement, ToolResult>? Handler { get; set; }

        public IReadOnlyList<ToolSpec> GetTools() => new[]
        {
            ToolSpec.Create("list_windows", "list", """{"type":"object","properties":{}}"""),
            ToolSpec.Create("focus_window", "focus", """{"type":"object","properties":{"title":{"type":"string"}},"required":["title"]}"""),
            ToolSpec.Create("wait", "wait", """{"type":"object","properties":{"seconds":{"type":"number"}}}"""),
            ToolSpec.Create("ui_elements", "ui", """{"type":"object","properties":{}}"""),
            ToolSpec.Create("screenshot", "shot", """{"type":"object","properties":{}}"""),
        };

        public Task<ToolResult> ExecuteAsync(string name, JsonElement arguments, CancellationToken ct)
        {
            Calls.Add((name, arguments.GetRawText()));
            if (Handler != null) return Task.FromResult(Handler(name, arguments));
            return Task.FromResult(ToolResult.Ok($"{name}-ok"));
        }
    }

    [Fact]
    public async Task Runner_executes_allowlisted_ops_without_llm_between_steps()
    {
        var tools = new FakeTools();
        var runner = new SkillRunner();
        var skill = BuiltInSkills.All.First(s => s.SkillId == "skill.desktop.list_windows");

        var result = await runner.RunAsync(skill, new Dictionary<string, string?>(), tools);

        Assert.True(result.Accepted);
        Assert.True(result.Completed);
        Assert.Contains("no LLM between ops", result.Message);
        Assert.Equal(new[] { "list_windows" }, tools.Calls.Select(c => c.Name).ToArray());
        Assert.Contains(result.Steps, s => s.Op == "list_windows" && s.Ok);
        Assert.Contains(result.Steps, s => s.Op == "report" && s.Ok);
        Assert.Contains("Open windows:", result.Report);
    }

    [Fact]
    public async Task Runner_binds_inputs_and_calls_focus_window()
    {
        var tools = new FakeTools();
        var runner = new SkillRunner();
        var skill = BuiltInSkills.All.First(s => s.SkillId == "skill.desktop.focus_window");

        var result = await runner.RunAsync(skill, new Dictionary<string, string?> { ["title"] = "Notepad" }, tools);

        Assert.True(result.Completed);
        Assert.Single(tools.Calls);
        Assert.Equal("focus_window", tools.Calls[0].Name);
        Assert.Contains("Notepad", tools.Calls[0].Args);
    }

    [Fact]
    public async Task Runner_blocks_staging_ops_by_default()
    {
        var skill = new SkillDefinition
        {
            SkillId = "skill.staging.click",
            Name = "Click",
            Purpose = "staging click",
            Aliases = { },
            Application = "other",
            Status = "candidate",
            RiskLevel = "medium",
            Version = "0.0.1",
            Inputs = { },
            Preconditions = { },
            Postconditions = { },
            Verification = { },
            Workflow =
            {
                new SkillStep { Step = 1, Op = "ui_click", Description = "click", UntestedDesktop = true, Args = { ["x"] = "1", ["y"] = "2" } },
            },
        };
        var plan = new SkillRunner().Plan(skill, new Dictionary<string, string?>());
        Assert.False(plan.Accepted);
        Assert.Contains(plan.Errors, e => e.Contains("staging", StringComparison.OrdinalIgnoreCase));

        var tools = new FakeTools();
        var allowed = await new SkillRunner().RunAsync(skill, new Dictionary<string, string?>(), tools,
            new SkillRunner.RunOptions(AllowStagingOps: true));
        Assert.True(allowed.Accepted);
        Assert.True(allowed.Completed);
        Assert.Equal("click", tools.Calls[0].Name);
    }

    [Fact]
    public async Task Runner_respects_stop_control_and_registers_steps()
    {
        var control = new AgentRunControl();
        control.BeginTurn();
        var tools = new FakeTools
        {
            Handler = (_, _) =>
            {
                control.RequestStop("test-stop");
                return ToolResult.Ok("ok");
            },
        };
        var skill = new SkillDefinition
        {
            SkillId = "skill.desktop.two_steps",
            Name = "Two",
            Purpose = "two list calls",
            Aliases = { },
            Application = "other",
            Status = "verified",
            RiskLevel = "read",
            Version = "1.0.0",
            Inputs = { },
            Preconditions = { },
            Postconditions = { },
            Verification = { },
            Workflow =
            {
                new SkillStep { Step = 1, Op = "list_windows", Description = "one" },
                new SkillStep { Step = 2, Op = "list_windows", Description = "two" },
            },
        };

        var result = await new SkillRunner().RunAsync(skill, new Dictionary<string, string?>(), tools, control: control);
        Assert.False(result.Completed);
        Assert.Contains("stopped", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(control.Steps >= 1);
    }

    [Fact]
    public void Registry_persists_and_seeds_builtins()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-skills-" + Guid.NewGuid().ToString("N"));
        var registry = new SkillRegistry(root);
        registry.EnsureCreated(seedBuiltIns: true);
        Assert.NotNull(registry.Get("skill.desktop.list_windows"));
        Assert.True(File.Exists(Path.Combine(root, "skill.desktop.list_windows.skill.json")));

        var again = new SkillRegistry(root);
        again.Reload();
        Assert.NotNull(again.Get("skill.desktop.focus_window"));
    }

    [Fact]
    public void Registry_remove_deletes_file_and_memory()
    {
        var root = Path.Combine(Path.GetTempPath(), "deskpilot-skills-" + Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new SkillRegistry(root);
            registry.EnsureCreated(seedBuiltIns: false);
            var skill = new SkillDefinition
            {
                SkillId = "skill.candidate.delete_me",
                Name = "Delete me",
                Purpose = "temp",
                Application = "other",
                Status = "candidate",
                RiskLevel = "read",
                Version = "1.0.0",
                Workflow =
                {
                    new SkillStep { Step = 1, Op = "list_windows", Description = "noop" },
                },
            };
            registry.Upsert(skill);
            var path = Path.Combine(root, "skill.candidate.delete_me.skill.json");
            Assert.True(File.Exists(path));
            Assert.True(registry.Remove("skill.candidate.delete_me"));
            Assert.Null(registry.Get("skill.candidate.delete_me"));
            Assert.False(File.Exists(path));
            Assert.False(registry.Remove("skill.candidate.delete_me"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Task_router_exact_alias_and_extracts_title()
    {
        var router = new TaskRouter();
        var skills = BuiltInSkills.All;
        var hit = router.Route("list windows", skills);
        Assert.True(hit.Matched);
        Assert.Equal("skill.desktop.list_windows", hit.Skill!.SkillId);
        Assert.Equal(1.0, hit.Confidence);

        var focus = router.Route("focus window \"Calculator\"", skills);
        Assert.True(focus.Matched);
        Assert.Equal("skill.desktop.focus_window", focus.Skill!.SkillId);
        Assert.Equal("Calculator", focus.ExtractedInputs["title"]);
    }

    [Fact]
    public async Task Wait_until_polls_observe_tool_until_match()
    {
        var n = 0;
        var tools = new FakeTools
        {
            Handler = (name, _) =>
            {
                n++;
                return n < 3
                    ? ToolResult.Ok("loading…")
                    : ToolResult.Ok("Ready Dialog visible");
            },
        };
        var skill = new SkillDefinition
        {
            SkillId = "skill.desktop.wait_ready",
            Name = "Wait ready",
            Purpose = "poll",
            Aliases = { },
            Application = "other",
            Status = "verified",
            RiskLevel = "read",
            Version = "1.0.0",
            Inputs = { },
            Preconditions = { },
            Postconditions = { },
            Verification = { },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "wait_until",
                    Description = "wait for Ready",
                    Args =
                    {
                        ["observe_op"] = "observe_a11y",
                        ["contains"] = "Ready Dialog",
                        ["timeout_seconds"] = "5",
                        ["poll_seconds"] = "0.1",
                    },
                },
            },
        };

        var result = await new SkillRunner().RunAsync(skill, new Dictionary<string, string?>(), tools);
        Assert.True(result.Completed);
        Assert.True(n >= 3);
        Assert.All(tools.Calls, c => Assert.Equal("ui_elements", c.Name));
    }
}
