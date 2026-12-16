using System.Text;
using System.Text.Json;
using DeskPilot.Core.Abstractions;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Performance;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.P6.Teach;
using DeskPilot.Core.P6.Video;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Learning;

/// <summary>
/// Feature-flagged tools for compile / corrections / teach / video scaffold / performance summary.
/// </summary>
public sealed class LearningToolHost : IToolHost
{
    private readonly Func<AppSettings> _settings;
    private readonly Func<SkillRegistry?> _registry;
    private readonly Func<CorrectionRecorder?> _corrections;
    private readonly Func<TeachSession> _teach;
    private readonly SkillCompiler _compiler = new();
    private readonly Func<VideoLearningScaffold> _video;
    private readonly Func<PerformanceMetricsStore> _perf;
    private readonly Func<IMemoryStore?> _store;

    public LearningToolHost(
        Func<AppSettings> settings,
        Func<SkillRegistry?> registry,
        Func<CorrectionRecorder?> corrections,
        Func<TeachSession> teach,
        Func<VideoLearningScaffold> video,
        Func<PerformanceMetricsStore> perf,
        Func<IMemoryStore?> store)
    {
        _settings = settings;
        _registry = registry;
        _corrections = corrections;
        _teach = teach;
        _video = video;
        _perf = perf;
        _store = store;
    }

    public IReadOnlyList<ToolSpec> GetTools()
    {
        var p6 = _settings().P6Agent ?? new P6AgentSettings();
        if (!p6.Enabled) return Array.Empty<ToolSpec>();

        var tools = new List<ToolSpec>
        {
            ToolSpec.Create("skill_compile",
                "Compile a candidate skill from a prior experience_id (successful tool calls) or require teach_finish. Never auto-verifies; never sets allows_bulk.",
                """{"type":"object","properties":{"purpose":{"type":"string"},"name":{"type":"string"},"application":{"type":"string"},"experience_id":{"type":"string","description":"Experience id whose tool calls to compile"},"register":{"type":"boolean","description":"If true, upsert candidate into the skill registry"}},"required":["purpose","experience_id"]}"""),
            ToolSpec.Create("memory_record_correction",
                "Record a human correction for future retrieval (sanitized). Prefer this when the user corrects the agent.",
                """{"type":"object","properties":{"original_interpretation":{"type":"string"},"original_action":{"type":"string"},"user_correction":{"type":"string"},"corrected_approach":{"type":"string"},"application":{"type":"string"},"classification":{"type":"string"}},"required":["original_interpretation","original_action","user_correction"]}"""),
        };

        if (p6.TeachModeEnabled)
        {
            tools.Add(ToolSpec.Create("teach_start",
                "Start Teach Mode recording for authorized process names only (UIA-first). Requires p6Agent.teachModeEnabled.",
                """{"type":"object","properties":{"task":{"type":"string"},"application":{"type":"string"},"authorized_processes":{"type":"array","items":{"type":"string"},"description":"Process names allowed to record, e.g. notepad, excel"}},"required":["task","authorized_processes"]}"""));
            tools.Add(ToolSpec.Create("teach_pause", "Pause Teach Mode capture.", """{"type":"object","properties":{}}"""));
            tools.Add(ToolSpec.Create("teach_resume", "Resume Teach Mode capture.", """{"type":"object","properties":{}}"""));
            tools.Add(ToolSpec.Create("teach_status", "Show teach session state and steps.", """{"type":"object","properties":{}}"""));
            tools.Add(ToolSpec.Create("teach_remove_step", "Mark a teach step removed.", """{"type":"object","properties":{"index":{"type":"integer"}},"required":["index"]}"""));
            tools.Add(ToolSpec.Create("teach_finish",
                "Finish teach capture and compile a candidate skill (optionally register).",
                """{"type":"object","properties":{"register":{"type":"boolean"}},"required":[]}"""));
            tools.Add(ToolSpec.Create("teach_cancel", "Cancel teach session without compiling.", """{"type":"object","properties":{}}"""));
        }

        if (p6.VideoLearningEnabled)
        {
            tools.Add(ToolSpec.Create("video_register",
                "Register an authorized video-learning job. Prefer local_path; remote URLs are not downloaded.",
                """{"type":"object","properties":{"title":{"type":"string"},"source_uri":{"type":"string"},"local_path":{"type":"string"},"provenance_notes":{"type":"string"},"authorized":{"type":"boolean"}},"required":["title","authorized"]}"""));
            tools.Add(ToolSpec.Create("video_ingest",
                "Ingest a local recording into an existing video job (hashes media; no download).",
                """{"type":"object","properties":{"job_id":{"type":"string"},"local_path":{"type":"string"}},"required":["job_id","local_path"]}"""));
            tools.Add(ToolSpec.Create("video_run_pipeline",
                "Run modular pipeline stages (optional FFmpeg/Whisper probed; skips if missing). Emits candidate skill stub for human review — never auto-verifies.",
                """{"type":"object","properties":{"job_id":{"type":"string"},"register_candidate":{"type":"boolean"}},"required":["job_id"]}"""));
            tools.Add(ToolSpec.Create("video_list", "List video-learning jobs.", """{"type":"object","properties":{}}"""));
        }

        if (p6.PerformanceUiEnabled)
        {
            tools.Add(ToolSpec.Create("performance_summary",
                "Show measured-only performance samples (never fabricated).",
                """{"type":"object","properties":{"limit":{"type":"integer"}}}"""));
        }

        return tools;
    }

    public async Task<ToolResult> ExecuteAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        var p6 = _settings().P6Agent ?? new P6AgentSettings();
        if (!p6.Enabled) return ToolResult.Error("P6 agent mode is disabled.");

        try
        {
            return name switch
            {
                "skill_compile" => await CompileAsync(arguments, ct).ConfigureAwait(false),
                "memory_record_correction" => await RecordCorrectionAsync(arguments, ct).ConfigureAwait(false),
                "teach_start" => TeachStart(arguments, p6),
                "teach_pause" => TeachOp(p6, t => t.Pause(), "paused"),
                "teach_resume" => TeachOp(p6, t => t.Resume(), "recording"),
                "teach_status" => TeachStatus(p6),
                "teach_remove_step" => TeachRemove(arguments, p6),
                "teach_finish" => await TeachFinishAsync(arguments, p6, ct).ConfigureAwait(false),
                "teach_cancel" => TeachOp(p6, t => t.Cancel(), "cancelled"),
                "video_register" => VideoRegister(arguments, p6),
                "video_ingest" => VideoIngest(arguments, p6),
                "video_run_pipeline" => VideoPipeline(arguments, p6),
                "video_list" => VideoList(p6),
                "performance_summary" => PerfSummary(arguments, p6),
                _ => ToolResult.Error($"Unknown learning tool '{name}'."),
            };
        }
        catch (Exception ex)
        {
            return ToolResult.Error(ex.Message);
        }
    }

    private async Task<ToolResult> CompileAsync(JsonElement args, CancellationToken ct)
    {
        var purpose = ReadString(args, "purpose") ?? "";
        var name = ReadString(args, "name");
        var application = ReadString(args, "application") ?? "other";
        var experienceId = ReadString(args, "experience_id");
        var register = ReadBool(args, "register");

        if (string.IsNullOrWhiteSpace(experienceId))
            return ToolResult.Error("experience_id is required (compile from a recorded experience). Use teach_finish for teach captures.");

        var store = _store() ?? throw new InvalidOperationException("Memory store not ready. Ensure P6 mode is enabled and a turn has started.");
        var experience = await store.GetExperienceAsync(experienceId!, ct).ConfigureAwait(false);
        if (experience == null)
            return ToolResult.Error($"Unknown experience_id '{experienceId}'.");

        if (experience.ToolCalls.Count == 0)
            return ToolResult.Error("Experience has no tool calls to compile.");

        // Prefer successes; compiler also drops fail/blocked.
        var result = _compiler.Compile(new SkillCompiler.CompileRequest(
            Purpose: purpose,
            Name: name,
            Application: string.IsNullOrWhiteSpace(application) ? experience.Application : application,
            ToolCalls: experience.ToolCalls,
            ProvenanceExperienceId: experience.ExperienceId,
            Aliases: new[] { purpose }));

        if (!result.Ok || result.Skill == null)
            return ToolResult.Error("Compile failed: " + string.Join("; ", result.Errors));

        if (register)
        {
            var registry = _registry() ?? throw new InvalidOperationException("Skill registry not ready.");
            registry.Upsert(result.Skill);
        }

        try
        {
            _perf().Record(new PerformanceMetricsStore.MetricSample
            {
                Kind = "teach_compile",
                SkillId = result.Skill.SkillId,
                DurationMs = 0,
                Ops = result.Skill.Workflow.Count,
                Completed = true,
                Measured = true,
            });
        }
        catch (Exception) { }

        var sb = new StringBuilder();
        sb.AppendLine($"COMPILED_CANDIDATE {result.Skill.SkillId}");
        sb.AppendLine($"status={result.Skill.Status} risk={result.Skill.RiskLevel} steps={result.Skill.Workflow.Count} allows_bulk={result.Skill.AllowsBulk}");
        foreach (var w in result.Warnings) sb.AppendLine("warning: " + w);
        sb.AppendLine(register ? "registered: true" : "registered: false (pass register=true to upsert)");
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private async Task<ToolResult> RecordCorrectionAsync(JsonElement args, CancellationToken ct)
    {
        var recorder = _corrections() ?? throw new InvalidOperationException("Correction recorder not ready.");
        var record = await recorder.RecordAsync(new CorrectionRecorder.CorrectionInput(
            OriginalInterpretation: ReadString(args, "original_interpretation") ?? "",
            OriginalAction: ReadString(args, "original_action") ?? "",
            UserCorrection: ReadString(args, "user_correction") ?? "",
            CorrectedApproach: ReadString(args, "corrected_approach"),
            Application: ReadString(args, "application"),
            Classification: ReadString(args, "classification") ?? "workflow_improvement"), ct).ConfigureAwait(false);
        return ToolResult.Ok($"Correction recorded as {record.ExperienceId} (confidence=user_preference).");
    }

    private ToolResult TeachStart(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.TeachModeEnabled) return ToolResult.Error("Teach Mode is disabled (p6Agent.teachModeEnabled).");
        var task = ReadString(args, "task") ?? "";
        var application = ReadString(args, "application") ?? "other";
        var procs = new List<string>();
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("authorized_processes", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var s = el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
                if (!string.IsNullOrWhiteSpace(s)) procs.Add(s!);
            }
        }
        _teach().Start(task, application, procs);
        return ToolResult.Ok($"Teach recording started for processes: {string.Join(", ", procs)}. Use the Teach window indicator; call teach_finish when done.");
    }

    private ToolResult TeachOp(P6AgentSettings p6, Action<TeachSession> action, string label)
    {
        if (!p6.TeachModeEnabled) return ToolResult.Error("Teach Mode is disabled.");
        action(_teach());
        return ToolResult.Ok("teach: " + label);
    }

    private ToolResult TeachStatus(P6AgentSettings p6)
    {
        if (!p6.TeachModeEnabled) return ToolResult.Error("Teach Mode is disabled.");
        var t = _teach();
        var sb = new StringBuilder();
        sb.AppendLine($"state={t.State}");
        sb.AppendLine($"task={t.TaskDescription}");
        sb.AppendLine($"authorized={string.Join(",", t.AuthorizedProcesses)}");
        foreach (var s in t.Steps.Where(x => !x.Removed))
            sb.AppendLine($"  {s.Index}. {s.Op} {(s.UntestedDesktop ? "[staging] " : "")}{s.Description}");
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private ToolResult TeachRemove(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.TeachModeEnabled) return ToolResult.Error("Teach Mode is disabled.");
        var index = args.TryGetProperty("index", out var i) && i.TryGetInt32(out var n) ? n : -1;
        return _teach().RemoveStep(index) ? ToolResult.Ok($"removed step {index}") : ToolResult.Error("step not found");
    }

    private async Task<ToolResult> TeachFinishAsync(JsonElement args, P6AgentSettings p6, CancellationToken ct)
    {
        if (!p6.TeachModeEnabled) return ToolResult.Error("Teach Mode is disabled.");
        var result = _teach().FinishAndCompile(_compiler);
        if (!result.Ok || result.Skill == null)
            return ToolResult.Error("Teach compile failed: " + string.Join("; ", result.Errors));

        var skill = result.Skill;
        var notes = result.Warnings.ToList();
        var settings = _settings();
        var profile = settings.ActiveProfile;
        if (profile != null)
        {
            var refined = await new SkillAiRefiner().TryRefineAsync(
                skill, skill.Purpose, skill.Application, profile, ct,
                modelOverride: string.IsNullOrWhiteSpace(p6.SkillHealModelOverride) ? null : p6.SkillHealModelOverride)
                .ConfigureAwait(false);
            if (refined.Ok && refined.Skill != null)
            {
                skill = refined.Skill;
                notes.AddRange(refined.Warnings);
                notes.Add(refined.Detail);
            }
            else
                notes.Add("AI refine unavailable: " + refined.Detail);
        }
        else
            notes.Add("AI refine unavailable: no active provider profile.");

        var register = ReadBool(args, "register");
        if (register)
        {
            var registry = _registry() ?? throw new InvalidOperationException("Skill registry not ready.");
            registry.Upsert(skill);
        }
        try
        {
            _perf().Record(new PerformanceMetricsStore.MetricSample
            {
                Kind = "teach_compile",
                SkillId = skill.SkillId,
                DurationMs = 0,
                Ops = skill.Workflow.Count,
                Completed = true,
                Measured = true,
            });
        }
        catch (Exception) { }

        var sb = new StringBuilder();
        sb.AppendLine($"TEACH_CANDIDATE {skill.SkillId}");
        sb.AppendLine($"status={skill.Status} allows_bulk={skill.AllowsBulk} steps={skill.Workflow.Count}");
        foreach (var w in notes.Take(16)) sb.AppendLine("warning: " + w);
        sb.AppendLine(register ? "registered: true" : "registered: false");
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private ToolResult VideoRegister(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.VideoLearningEnabled) return ToolResult.Error("Video Learning is disabled.");
        var authorized = ReadBool(args, "authorized");
        var job = _video().Register(
            ReadString(args, "title") ?? "",
            authorized,
            ReadString(args, "source_uri"),
            ReadString(args, "local_path"),
            ReadString(args, "provenance_notes"));
        var deps = job.OptionalDeps;
        return ToolResult.Ok(
            $"video job {job.JobId} registered at stage={job.Stage}; ffmpeg={(deps?.Ffmpeg == true ? "yes" : "no")} whisper={(deps?.Whisper == true ? "yes" : "no")}.");
    }

    private ToolResult VideoIngest(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.VideoLearningEnabled) return ToolResult.Error("Video Learning is disabled.");
        var jobId = ReadString(args, "job_id") ?? "";
        var path = ReadString(args, "local_path") ?? "";
        var job = _video().IngestLocal(jobId, path);
        return ToolResult.Ok($"ingested {job.LocalPath} sha256={job.MediaSha256} stage={job.Stage}");
    }

    private ToolResult VideoPipeline(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.VideoLearningEnabled) return ToolResult.Error("Video Learning is disabled.");
        var jobId = ReadString(args, "job_id") ?? "";
        var register = !args.TryGetProperty("register_candidate", out _) || ReadBool(args, "register_candidate");
        SkillRegistry? registry = null;
        if (register)
        {
            registry = _registry();
        }
        var job = _video().RunPipeline(jobId, emitCandidateSkill: true, registry: registry);
        var sb = new StringBuilder();
        sb.AppendLine($"pipeline complete stage={job.Stage}");
        if (!string.IsNullOrWhiteSpace(job.CandidateSkillId))
            sb.AppendLine($"candidate_skill_id={job.CandidateSkillId} (NOT verified)");
        foreach (var n in job.Notes.TakeLast(5))
            sb.AppendLine("- " + n);
        return ToolResult.Ok(sb.ToString().TrimEnd());
    }

    private ToolResult VideoList(P6AgentSettings p6)
    {
        if (!p6.VideoLearningEnabled) return ToolResult.Error("Video Learning is disabled.");
        var sb = new StringBuilder();
        foreach (var job in _video().List())
            sb.AppendLine($"{job.JobId} [{job.Stage}] {job.Title}");
        return ToolResult.Ok(sb.Length == 0 ? "No video jobs." : sb.ToString().TrimEnd());
    }

    private ToolResult PerfSummary(JsonElement args, P6AgentSettings p6)
    {
        if (!p6.PerformanceUiEnabled) return ToolResult.Error("Performance UI is disabled.");
        var limit = args.TryGetProperty("limit", out var l) && l.TryGetInt32(out var n) ? n : 50;
        return ToolResult.Ok(_perf().Summarize(limit));
    }

    private static string? ReadString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    private static bool ReadBool(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var v)) return false;
        return v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b);
    }
}
