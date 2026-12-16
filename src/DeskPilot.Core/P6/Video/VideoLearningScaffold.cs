using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Video;

/// <summary>
/// Modular Video Learning pipeline. Can ingest a local recording path, probe optional tools
/// (FFmpeg/Whisper), advance staged state, and emit a <b>candidate</b> skill stub for human review.
/// Never downloads remote media. Never auto-verifies skills. Heavy deps are optional.
/// </summary>
public sealed class VideoLearningScaffold
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public enum Stage
    {
        Registered,
        AwaitingMedia,
        MediaIngested,
        TranscriptionPending,
        TranscriptionSkipped,
        KeyframesPending,
        KeyframesSkipped,
        CandidateExtractionPending,
        NeedsHumanReview,
        Suspended,
    }

    public sealed class OptionalDeps
    {
        [JsonPropertyName("ffmpeg")]
        public bool Ffmpeg { get; set; }

        [JsonPropertyName("ffmpeg_path")]
        public string? FfmpegPath { get; set; }

        [JsonPropertyName("whisper")]
        public bool Whisper { get; set; }

        [JsonPropertyName("whisper_path")]
        public string? WhisperPath { get; set; }

        [JsonPropertyName("notes")]
        public string Notes { get; set; } = "";
    }

    public sealed class VideoJob
    {
        [JsonPropertyName("job_id")]
        public string JobId { get; set; } = "";

        [JsonPropertyName("title")]
        public string Title { get; set; } = "";

        [JsonPropertyName("source_uri")]
        public string? SourceUri { get; set; }

        [JsonPropertyName("local_path")]
        public string? LocalPath { get; set; }

        [JsonPropertyName("media_sha256")]
        public string? MediaSha256 { get; set; }

        [JsonPropertyName("media_bytes")]
        public long? MediaBytes { get; set; }

        [JsonPropertyName("transcript_path")]
        public string? TranscriptPath { get; set; }

        [JsonPropertyName("keyframes_dir")]
        public string? KeyframesDir { get; set; }

        [JsonPropertyName("candidate_skill_id")]
        public string? CandidateSkillId { get; set; }

        [JsonPropertyName("provenance_notes")]
        public string ProvenanceNotes { get; set; } = "";

        [JsonPropertyName("authorized_by_user")]
        public bool AuthorizedByUser { get; set; }

        [JsonPropertyName("stage")]
        public string Stage { get; set; } = nameof(VideoLearningScaffold.Stage.Registered);

        [JsonPropertyName("created_utc")]
        public string CreatedUtc { get; set; } = "";

        [JsonPropertyName("updated_utc")]
        public string? UpdatedUtc { get; set; }

        [JsonPropertyName("optional_deps")]
        public OptionalDeps? OptionalDeps { get; set; }

        [JsonPropertyName("notes")]
        public List<string> Notes { get; set; } = new();
    }

    private readonly string _root;

    public VideoLearningScaffold(string? rootDirectory = null)
    {
        _root = rootDirectory ?? Path.Combine(AppPaths.LocalRoot, "video-learning");
    }

    public string Root => _root;

    public VideoJob Register(string title, bool authorizedByUser, string? sourceUri = null, string? localPath = null, string? provenanceNotes = null)
    {
        if (!authorizedByUser)
            throw new InvalidOperationException("Video learning requires explicit user authorization for the source.");
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("title required");

        Directory.CreateDirectory(_root);
        var job = new VideoJob
        {
            JobId = "vid_" + Guid.NewGuid().ToString("N"),
            Title = title.Trim(),
            SourceUri = string.IsNullOrWhiteSpace(sourceUri) ? null : sourceUri.Trim(),
            LocalPath = string.IsNullOrWhiteSpace(localPath) ? null : localPath.Trim(),
            ProvenanceNotes = provenanceNotes?.Trim() ?? "",
            AuthorizedByUser = true,
            Stage = string.IsNullOrWhiteSpace(localPath) ? nameof(Stage.AwaitingMedia) : nameof(Stage.Registered),
            CreatedUtc = DateTimeOffset.UtcNow.ToString("O"),
            OptionalDeps = ProbeOptionalDeps(),
            Notes =
            {
                "Modular pipeline: local ingest works without FFmpeg/Whisper; those tools are optional.",
                "Video-derived workflows remain candidates until tested on the user's desktop.",
                "No remote download in this build.",
            },
        };
        if (!string.IsNullOrWhiteSpace(localPath))
            IngestLocalInto(job, localPath!);
        Save(job);
        return job;
    }

    /// <summary>Attach and hash a local recording. Does not download URLs.</summary>
    public VideoJob IngestLocal(string jobId, string localPath)
    {
        var job = Get(jobId) ?? throw new InvalidOperationException("Unknown video job.");
        if (!job.AuthorizedByUser)
            throw new InvalidOperationException("Job is not authorized.");
        IngestLocalInto(job, localPath);
        Save(job);
        return job;
    }

    /// <summary>
    /// Advance modular stages. When FFmpeg/Whisper are missing, stages are skipped with notes
    /// (not failures). Optionally emit a candidate skill stub for human review.
    /// </summary>
    public VideoJob RunPipeline(string jobId, bool emitCandidateSkill = true, SkillRegistry? registry = null)
    {
        var job = Get(jobId) ?? throw new InvalidOperationException("Unknown video job.");
        if (string.IsNullOrWhiteSpace(job.LocalPath) || !File.Exists(job.LocalPath))
            throw new InvalidOperationException("Ingest a local recording before running the pipeline.");

        job.OptionalDeps = ProbeOptionalDeps();
        var workDir = Path.Combine(_root, job.JobId);
        Directory.CreateDirectory(workDir);

        // Transcription (optional)
        if (job.OptionalDeps.Whisper)
        {
            job.Stage = nameof(Stage.TranscriptionPending);
            job.Notes.Add("Whisper detected at " + job.OptionalDeps.WhisperPath + " — not invoked automatically in this build (opt-in future). Stage marked pending for human/tooling.");
            job.TranscriptPath = Path.Combine(workDir, "transcript.pending.txt");
            File.WriteAllText(job.TranscriptPath, "# Pending Whisper transcription\n# Title: " + job.Title + "\n# Media: " + job.LocalPath + "\n");
        }
        else
        {
            job.Stage = nameof(Stage.TranscriptionSkipped);
            job.Notes.Add("Whisper not found on PATH — transcription skipped (optional dependency).");
        }

        // Keyframes (optional)
        if (job.OptionalDeps.Ffmpeg)
        {
            job.Stage = nameof(Stage.KeyframesPending);
            job.KeyframesDir = Path.Combine(workDir, "keyframes");
            Directory.CreateDirectory(job.KeyframesDir);
            job.Notes.Add("FFmpeg detected at " + job.OptionalDeps.FfmpegPath + " — keyframe extraction not auto-run (optional). Directory prepared.");
        }
        else
        {
            job.Stage = nameof(Stage.KeyframesSkipped);
            job.Notes.Add("FFmpeg not found on PATH — keyframes skipped (optional dependency).");
        }

        job.Stage = nameof(Stage.CandidateExtractionPending);
        if (emitCandidateSkill)
        {
            var skill = BuildCandidateStub(job);
            var errors = SkillValidator.Validate(skill);
            if (errors.Count == 0)
            {
                job.CandidateSkillId = skill.SkillId;
                if (registry != null)
                    registry.Upsert(skill);
                else
                {
                    var skillPath = Path.Combine(workDir, skill.SkillId + ".skill.json");
                    File.WriteAllText(skillPath, JsonSerializer.Serialize(skill, SkillRegistry.JsonOptions));
                }
                job.Notes.Add("Emitted candidate skill stub `" + skill.SkillId + "` — not verified; human review required.");
            }
            else
            {
                job.Notes.Add("Candidate stub validation failed: " + string.Join("; ", errors));
            }
        }

        job.Stage = nameof(Stage.NeedsHumanReview);
        job.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
        Save(job);
        return job;
    }

    public static OptionalDeps ProbeOptionalDeps()
    {
        var ffmpeg = FindOnPath("ffmpeg");
        var whisper = FindOnPath("whisper") ?? FindOnPath("whisper.cpp") ?? FindOnPath("whisper-cli");
        return new OptionalDeps
        {
            Ffmpeg = ffmpeg != null,
            FfmpegPath = ffmpeg,
            Whisper = whisper != null,
            WhisperPath = whisper,
            Notes = "Optional tools probed via PATH only. Absence is OK — pipeline continues with skips.",
        };
    }

    public IReadOnlyList<VideoJob> List()
    {
        if (!Directory.Exists(_root)) return Array.Empty<VideoJob>();
        var list = new List<VideoJob>();
        foreach (var file in Directory.EnumerateFiles(_root, "*.job.json"))
        {
            try
            {
                var job = JsonSerializer.Deserialize<VideoJob>(File.ReadAllText(file), JsonOptions);
                if (job != null) list.Add(job);
            }
            catch (Exception) { }
        }
        return list.OrderByDescending(j => j.CreatedUtc).ToList();
    }

    public VideoJob? Get(string jobId) => List().FirstOrDefault(j => j.JobId == jobId);

    public VideoJob Advance(string jobId, Stage stage, string? note = null)
    {
        var job = Get(jobId) ?? throw new InvalidOperationException("Unknown video job.");
        job.Stage = stage.ToString();
        job.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
        if (!string.IsNullOrWhiteSpace(note)) job.Notes.Add(note.Trim());
        Save(job);
        return job;
    }

    private void IngestLocalInto(VideoJob job, string localPath)
    {
        var path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(localPath.Trim().Trim('"')));
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Remote URLs are not downloaded. Provide a local file path.");
        if (!File.Exists(path))
            throw new FileNotFoundException("Local recording not found.", path);

        var info = new FileInfo(path);
        if (info.Length <= 0) throw new InvalidOperationException("Local recording is empty.");
        if (info.Length > 2L * 1024 * 1024 * 1024)
            throw new InvalidOperationException("Local recording exceeds 2 GiB safety limit for this build.");

        job.LocalPath = path;
        job.MediaBytes = info.Length;
        job.MediaSha256 = HashFile(path);
        job.Stage = nameof(Stage.MediaIngested);
        job.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
        job.Notes.Add($"Ingested local media ({info.Length} bytes, sha256={job.MediaSha256[..12]}…).");
    }

    private static SkillDefinition BuildCandidateStub(VideoJob job)
    {
        var slug = "video_" + (job.JobId.Length > 8 ? job.JobId[^8..] : job.JobId);
        return new SkillDefinition
        {
            SkillId = "skill.candidate." + slug,
            Name = "From video: " + Truncate(job.Title, 50),
            Purpose = "Candidate workflow derived from authorized video `" + job.Title + "`. Needs human segmentation and desktop verification.",
            Aliases = { job.Title },
            Application = "other",
            Status = "candidate",
            RiskLevel = "read",
            Version = "0.0.1-video",
            Inputs = { },
            Preconditions =
            {
                "Human reviewed video segments",
                "Environment matches recording assumptions",
            },
            Postconditions = { "No desktop mutation claimed from video alone" },
            Verification = { "Test on user desktop before any verified status" },
            KnownLimitations =
            {
                "Video ≠ verified",
                "provenance:video:" + job.JobId,
                job.MediaSha256 != null ? "media_sha256:" + job.MediaSha256 : "media_sha256:unknown",
                "Optional FFmpeg/Whisper were " + (job.OptionalDeps?.Ffmpeg == true ? "ffmpeg=yes" : "ffmpeg=no") +
                    "/" + (job.OptionalDeps?.Whisper == true ? "whisper=yes" : "whisper=no"),
            },
            Workflow =
            {
                new SkillStep
                {
                    Step = 1,
                    Op = "propose",
                    Description = "Human must map video segments to allowlisted ops",
                    Args = { ["message"] = "Video job " + job.JobId + " awaiting human procedure extraction." },
                },
                new SkillStep
                {
                    Step = 2,
                    Op = "report",
                    Description = "Report candidate-only status",
                    Args = { ["message"] = "Video-derived candidate — not production_eligible." },
                },
            },
            MutatesSchedule = false,
            AllowsBulk = false,
            Stats = new SkillStats(),
        };
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? FindOnPath(string name)
    {
        try
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            var exts = OperatingSystem.IsWindows()
                ? new[] { "", ".exe", ".cmd", ".bat" }
                : new[] { "" };
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var ext in exts)
                {
                    var candidate = Path.Combine(dir, name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch (Exception) { }
        return null;
    }

    private void Save(VideoJob job)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, job.JobId + ".job.json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(job, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max].Trim() + "…";
}
