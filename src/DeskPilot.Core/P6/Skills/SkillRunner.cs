using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.Runtime;

namespace DeskPilot.Core.P6.Skills;

/// <summary>
/// Deterministic Skill Runner: executes allowlisted ops through an existing <see cref="IToolHost"/>
/// (SafetyGuard / mutation gate / computer tools) with <b>no LLM between operations</b>.
/// </summary>
public sealed class SkillRunner
{
    public sealed record RunOptions(
        bool AllowStagingOps = false,
        bool RequireVerifiedStatus = false,
        int MaxOps = 80,
        double DefaultWaitSeconds = 0.5,
        double MaxPollSeconds = 30,
        double DefaultPollIntervalSeconds = 0.5);

    public sealed record RunPlan(
        SkillDefinition Skill,
        IReadOnlyList<PlannedStep> Steps,
        IReadOnlyList<string> Warnings);

    public sealed record PlannedStep(
        int Step,
        string Op,
        string? DeskPilotTool,
        string Description,
        bool StagingOnly,
        bool LocalOnly);

    public sealed record StepResult(
        int Step,
        string Op,
        string? Tool,
        bool Ok,
        bool Skipped,
        string Message,
        TimeSpan Duration);

    public sealed record ExecutionResult(
        bool Accepted,
        bool Completed,
        string Message,
        RunPlan? Plan,
        IReadOnlyList<string> Errors,
        IReadOnlyList<StepResult> Steps,
        string Report,
        TimeSpan Duration)
    {
        public static ExecutionResult Reject(string message, IReadOnlyList<string> errors, RunPlan? plan = null) =>
            new(false, false, message, plan, errors, Array.Empty<StepResult>(), "", TimeSpan.Zero);
    }

    /// <summary>Validate and build an execution plan without performing desktop actions.</summary>
    public ExecutionResult Plan(SkillDefinition skill, IReadOnlyDictionary<string, string?>? inputs = null, RunOptions? options = null)
    {
        options ??= new RunOptions();
        var errors = SkillValidator.Validate(skill).ToList();
        errors.AddRange(SkillValidator.ValidateInputs(skill, inputs));

        if (skill.Status is "suspended" or "deprecated")
            errors.Add($"skill status '{skill.Status}' is not executable");
        if (options.RequireVerifiedStatus && skill.Status is not ("verified" or "production_eligible"))
            errors.Add($"RequireVerifiedStatus: skill status '{skill.Status}' is not verified/production_eligible");

        var warnings = new List<string>();
        var steps = new List<PlannedStep>();
        if (skill.Workflow != null)
        {
            foreach (var step in skill.Workflow.OrderBy(s => s.Step))
            {
                var map = SkillOpMap.Get(step.Op);
                if (map == null) continue;
                if ((map.StagingOnly || step.UntestedDesktop) && !options.AllowStagingOps)
                    errors.Add($"step {step.Step}: staging/untested op '{step.Op}' blocked (AllowStagingOps=false)");
                if (map.StagingOnly || step.UntestedDesktop)
                    warnings.Add($"Step {step.Step} ({step.Op}) is staging-only / untested desktop.");
                steps.Add(new PlannedStep(step.Step, step.Op, map.LocalOnly ? null : map.DeskPilotTool, step.Description, map.StagingOnly || step.UntestedDesktop, map.LocalOnly));
            }
        }

        if (skill.MutatesSchedule)
            warnings.Add("Skill mutates schedule data; scoped approval is required at the tool boundary.");

        if (errors.Count > 0)
            return ExecutionResult.Reject("Skill validation failed.", errors);

        var plan = new RunPlan(skill, steps, warnings);
        return new ExecutionResult(true, false, "Skill plan validated.", plan, Array.Empty<string>(), Array.Empty<StepResult>(), "", TimeSpan.Zero);
    }

    /// <summary>
    /// Execute the skill deterministically through <paramref name="tools"/>.
    /// Pass the same guarded desktop tool host used by the agent (SafetyGuard + gates).
    /// Optional <paramref name="control"/> enforces stop signals and per-turn step accounting.
    /// </summary>
    public async Task<ExecutionResult> RunAsync(
        SkillDefinition skill,
        IReadOnlyDictionary<string, string?> inputs,
        IToolHost tools,
        RunOptions? options = null,
        AgentRunControl? control = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(tools);
        options ??= new RunOptions();
        inputs ??= new Dictionary<string, string?>();

        var effectiveInputs = new Dictionary<string, string?>(inputs, StringComparer.Ordinal);
        ApplyOptionalDefaults(skill, effectiveInputs, options);

        var planned = Plan(skill, effectiveInputs, options);
        if (!planned.Accepted || planned.Plan == null)
            return planned;

        var sw = Stopwatch.StartNew();
        var stepResults = new List<StepResult>();
        var report = new StringBuilder();
        string? lastText = null;
        int ops = 0;

        foreach (var step in skill.Workflow.OrderBy(s => s.Step))
        {
            ct.ThrowIfCancellationRequested();
            if (control?.IsStopRequested == true)
            {
                stepResults.Add(new StepResult(step.Step, step.Op, null, false, false, $"STOPPED: {control.StopReason}", TimeSpan.Zero));
                return Finish(false, "Skill stopped by user/control.", planned.Plan, stepResults, report, sw);
            }
            if (ops >= options.MaxOps)
                return Finish(false, $"Skill exceeded MaxOps ({options.MaxOps}).", planned.Plan, stepResults, report, sw);

            var map = SkillOpMap.Get(step.Op)!;
            var bound = SkillParameterBinder.BindArgs(step.Args, effectiveInputs);
            StripUnresolvedOptionalArgs(skill, bound);

            var unresolved = bound.Values.SelectMany(SkillParameterBinder.FindUnresolved)
                .Concat(SkillParameterBinder.FindUnresolved(step.ExpectedState))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (unresolved.Count > 0)
            {
                var msg = $"Unresolved parameters: {string.Join(", ", unresolved.Select(u => "{{" + u + "}}"))}";
                stepResults.Add(new StepResult(step.Step, step.Op, map.LocalOnly ? null : map.DeskPilotTool, false, IsSkipOnFailure(step), msg, TimeSpan.Zero));
                if (!ShouldContinueOnFailure(step))
                    return Finish(false, msg, planned.Plan, stepResults, report, sw);
                continue;
            }

            var stepSw = Stopwatch.StartNew();
            try
            {
                if (map.LocalOnly || step.Op is "validate" or "report" or "propose" or "wait_until" or "checkpoint")
                {
                    var local = await ExecuteLocalAsync(step, bound, effectiveInputs, tools, lastText, options, control, ct).ConfigureAwait(false);
                    ops += local.ToolCalls;
                    lastText = local.LastText ?? lastText;
                    stepSw.Stop();
                    var skipped = !local.Ok && IsSkipOnFailure(step);
                    stepResults.Add(new StepResult(step.Step, step.Op, map.LocalOnly ? null : map.DeskPilotTool, local.Ok, skipped || local.Skipped, local.Message, stepSw.Elapsed));
                    if (local.ReportFragment != null) report.AppendLine(local.ReportFragment);
                    if (!local.Ok && !local.Skipped && !ShouldContinueOnFailure(step))
                        return Finish(false, local.Message, planned.Plan, stepResults, report, sw);
                    continue;
                }

                // Desktop op through the provided tool host (SafetyGuard / gates apply).
                RegisterStep(control);
                ops++;
                var toolName = map.DeskPilotTool;
                var args = SkillParameterBinder.ToToolArguments(bound);
                var result = await tools.ExecuteAsync(toolName, args, ct).ConfigureAwait(false);
                lastText = result.Text;
                stepSw.Stop();

                var ok = !result.IsError;
                var expected = SkillParameterBinder.Substitute(step.ExpectedState, effectiveInputs);
                string message;
                if (ok && !string.IsNullOrWhiteSpace(expected) &&
                    (result.Text == null || result.Text.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0))
                {
                    ok = false;
                    message = $"Checkpoint failed: expected_state '{expected}' not found in tool result.";
                }
                else message = Trim(result.Text);

                stepResults.Add(new StepResult(step.Step, step.Op, toolName, ok, !ok && IsSkipOnFailure(step), message, stepSw.Elapsed));
                if (!ok && !ShouldContinueOnFailure(step))
                    return Finish(false, $"Tool '{toolName}' failed.", planned.Plan, stepResults, report, sw);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested || control?.IsStopRequested == true)
            {
                stepSw.Stop();
                stepResults.Add(new StepResult(step.Step, step.Op, map.DeskPilotTool, false, false, "Cancelled.", stepSw.Elapsed));
                return Finish(false, "Skill cancelled.", planned.Plan, stepResults, report, sw);
            }
            catch (Exception ex)
            {
                stepSw.Stop();
                stepResults.Add(new StepResult(step.Step, step.Op, map.DeskPilotTool, false, IsSkipOnFailure(step), ex.Message, stepSw.Elapsed));
                if (!ShouldContinueOnFailure(step))
                    return Finish(false, $"Step {step.Step} threw: {ex.Message}", planned.Plan, stepResults, report, sw);
            }
        }

        return Finish(true, "Skill completed deterministically (no LLM between ops).", planned.Plan, stepResults, report, sw);
    }

    /// <summary>Back-compat plan entry; prefer <see cref="RunAsync"/> for real execution.</summary>
    public ExecutionResult TryRun(SkillDefinition skill, IReadOnlyDictionary<string, string?>? inputs = null) =>
        Plan(skill, inputs);

    private static ExecutionResult Finish(
        bool completed, string message, RunPlan plan, List<StepResult> steps, StringBuilder report, Stopwatch sw)
    {
        sw.Stop();
        return new ExecutionResult(true, completed, message, plan, Array.Empty<string>(), steps, report.ToString().Trim(), sw.Elapsed);
    }

    private static bool ShouldContinueOnFailure(SkillStep step)
    {
        var mode = (step.OnFailure ?? "abort").Trim().ToLowerInvariant();
        return mode is "continue" or "skip";
    }

    private static bool IsSkipOnFailure(SkillStep step) =>
        string.Equals(step.OnFailure, "skip", StringComparison.OrdinalIgnoreCase);

    private sealed record LocalOutcome(bool Ok, bool Skipped, string Message, string? LastText, string? ReportFragment, int ToolCalls);

    private async Task<LocalOutcome> ExecuteLocalAsync(
        SkillStep step,
        Dictionary<string, string?> bound,
        IReadOnlyDictionary<string, string?> inputs,
        IToolHost tools,
        string? lastText,
        RunOptions options,
        AgentRunControl? control,
        CancellationToken ct)
    {
        switch (step.Op)
        {
            case "report":
            {
                var msg = bound.GetValueOrDefault("message") ?? step.Description;
                var body = string.IsNullOrWhiteSpace(lastText) ? msg : msg + "\n" + lastText;
                return new LocalOutcome(true, false, "reported", lastText, body, 0);
            }
            case "propose":
                return new LocalOutcome(true, false, "proposal recorded (no mutation)", lastText,
                    "PROPOSE: " + (bound.GetValueOrDefault("message") ?? step.Description), 0);
            case "validate":
            {
                var expected = SkillParameterBinder.Substitute(step.ExpectedState, inputs);
                if (string.IsNullOrWhiteSpace(expected))
                    expected = bound.GetValueOrDefault("contains");
                if (string.IsNullOrWhiteSpace(expected))
                    return new LocalOutcome(false, false, "validate requires expected_state or args.contains", lastText, null, 0);
                if (string.IsNullOrEmpty(lastText) || lastText.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
                    return new LocalOutcome(false, false, $"validate failed: '{expected}' not found", lastText, null, 0);
                return new LocalOutcome(true, false, "validated", lastText, null, 0);
            }
            case "wait_until":
            {
                var contains = bound.GetValueOrDefault("contains")
                    ?? SkillParameterBinder.Substitute(step.ExpectedState, inputs);
                if (string.IsNullOrWhiteSpace(contains))
                    return new LocalOutcome(false, false, "wait_until requires contains/expected_state", lastText, null, 0);

                var observeOp = bound.GetValueOrDefault("observe_op") ?? bound.GetValueOrDefault("tool") ?? "observe_a11y";
                var observeMap = SkillOpMap.Get(observeOp);
                if (observeMap == null || observeMap.LocalOnly)
                    return new LocalOutcome(false, false, $"wait_until observe_op '{observeOp}' is not a desktop observe tool", lastText, null, 0);
                if ((observeMap.StagingOnly || step.UntestedDesktop) && !options.AllowStagingOps)
                    return new LocalOutcome(false, false, "wait_until observe_op is staging-blocked", lastText, null, 0);

                if (!double.TryParse(bound.GetValueOrDefault("timeout_seconds") ?? options.MaxPollSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var timeout))
                    timeout = options.MaxPollSeconds;
                timeout = Math.Clamp(timeout, 0.1, options.MaxPollSeconds);
                if (!double.TryParse(bound.GetValueOrDefault("poll_seconds") ?? options.DefaultPollIntervalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var poll))
                    poll = options.DefaultPollIntervalSeconds;
                poll = Math.Clamp(poll, 0.1, 5);

                var deadline = DateTime.UtcNow.AddSeconds(timeout);
                var calls = 0;
                string? text = lastText;
                // Drop wait_until-only keys before building observe args.
                var observeArgs = SkillParameterBinder.ToToolArguments(bound);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (control?.IsStopRequested == true)
                        return new LocalOutcome(false, false, $"STOPPED: {control.StopReason}", text, null, calls);
                    RegisterStep(control);
                    calls++;
                    var result = await tools.ExecuteAsync(observeMap.DeskPilotTool, observeArgs, ct).ConfigureAwait(false);
                    text = result.Text;
                    if (!result.IsError && text != null && text.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                        return new LocalOutcome(true, false, "wait_until satisfied", text, null, calls);
                    if (DateTime.UtcNow >= deadline)
                        return new LocalOutcome(false, false, $"wait_until timed out after {timeout:0.#}s waiting for '{contains}'", text, null, calls);
                    await Task.Delay(TimeSpan.FromSeconds(poll), ct).ConfigureAwait(false);
                }
            }
            case "checkpoint":
            {
                // Observe then validate — uses screenshot by default mapping.
                RegisterStep(control);
                var map = SkillOpMap.Get("checkpoint")!;
                var args = SkillParameterBinder.ToToolArguments(bound);
                var result = await tools.ExecuteAsync(map.DeskPilotTool, args, ct).ConfigureAwait(false);
                var expected = SkillParameterBinder.Substitute(step.ExpectedState, inputs) ?? bound.GetValueOrDefault("contains");
                if (result.IsError)
                    return new LocalOutcome(false, false, result.Text, result.Text, null, 1);
                if (!string.IsNullOrWhiteSpace(expected) &&
                    (result.Text == null || result.Text.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0))
                    return new LocalOutcome(false, false, $"checkpoint expected_state '{expected}' not found", result.Text, null, 1);
                return new LocalOutcome(true, false, "checkpoint ok", result.Text, null, 1);
            }
            default:
                return new LocalOutcome(false, false, $"Unsupported local op '{step.Op}'", lastText, null, 0);
        }
    }

    private static void ApplyOptionalDefaults(SkillDefinition skill, Dictionary<string, string?> inputs, RunOptions options)
    {
        foreach (var input in skill.Inputs.Where(i => !i.Required))
        {
            if (inputs.TryGetValue(input.Name, out var v) && !string.IsNullOrWhiteSpace(v)) continue;
            if (string.Equals(input.Name, "seconds", StringComparison.OrdinalIgnoreCase))
                inputs[input.Name] = options.DefaultWaitSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static void StripUnresolvedOptionalArgs(SkillDefinition skill, Dictionary<string, string?> bound)
    {
        foreach (var key in bound.Keys.ToList())
        {
            var unresolved = SkillParameterBinder.FindUnresolved(bound[key]);
            if (unresolved.Count == 0) continue;
            if (unresolved.All(u => skill.Inputs.Any(i => i.Name == u && !i.Required)))
                bound.Remove(key);
        }
    }

    private static void RegisterStep(AgentRunControl? control)
    {
        if (control == null) return;
        control.RegisterStep();
    }

    private static string Trim(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 240 ? text : text[..240] + "…";
    }
}
