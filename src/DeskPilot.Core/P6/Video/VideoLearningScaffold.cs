using System.Text.Json;
using System.Text.Json.Serialization;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Video;

/// <summary>
/// Scaffold for Video Learning (Phase 4). Registers provenance and staged pipeline state only.
/// Does not download media, run FFmpeg/Whisper, or claim verified skills from video.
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
        TranscriptionPending,
        KeyframesPending,
        CandidateExtractionPending,
        NeedsHumanReview,
        Suspended,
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

        [JsonPropertyName("provenance_notes")]
        public string ProvenanceNotes { get; set; } = "";

        [JsonPropertyName("authorized_by_user")]
        public bool AuthorizedByUser { get; set; }

        [JsonPropertyName("stage")]
        public string Stage { get; set; } = nameof(VideoLearningScaffold.Stage.Registered);

        [JsonPropertyName("created_utc")]
        public string CreatedUtc { get; set; } = "";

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
            Stage = nameof(Stage.AwaitingMedia),
            CreatedUtc = DateTimeOffset.UtcNow.ToString("O"),
            Notes =
            {
                "Scaffold only: no automatic download, transcription, or skill verification in this build.",
                "Video-derived workflows remain candidates until tested on the user's desktop.",
            },
        };
        Save(job);
        return job;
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
        if (!string.IsNullOrWhiteSpace(note)) job.Notes.Add(note.Trim());
        Save(job);
        return job;
    }

    private void Save(VideoJob job)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, job.JobId + ".job.json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(job, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}
