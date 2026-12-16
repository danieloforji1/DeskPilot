using System.Text.Json;
using System.Text.Json.Serialization;
using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6.Performance;

/// <summary>
/// Measured-only performance history (Phase 5 scaffold). Never fabricates metrics.
/// </summary>
public sealed class PerformanceMetricsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public sealed class MetricSample
    {
        [JsonPropertyName("sample_id")]
        public string SampleId { get; set; } = "";

        [JsonPropertyName("kind")]
        public string Kind { get; set; } = ""; // skill_run | teach_compile | discovery_turn

        [JsonPropertyName("skill_id")]
        public string? SkillId { get; set; }

        [JsonPropertyName("duration_ms")]
        public int DurationMs { get; set; }

        [JsonPropertyName("ops")]
        public int Ops { get; set; }

        [JsonPropertyName("model_calls")]
        public int? ModelCalls { get; set; }

        [JsonPropertyName("completed")]
        public bool Completed { get; set; }

        [JsonPropertyName("measured")]
        public bool Measured { get; set; } = true;

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = "";
    }

    private readonly string _path;
    private readonly object _gate = new();

    public PerformanceMetricsStore(string? filePath = null)
    {
        _path = filePath ?? Path.Combine(AppPaths.LocalRoot, "performance-metrics.json");
    }

    public void Record(MetricSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (!sample.Measured) throw new ArgumentException("Only measured samples may be stored.");
        sample.SampleId = string.IsNullOrWhiteSpace(sample.SampleId) ? "perf_" + Guid.NewGuid().ToString("N") : sample.SampleId;
        sample.Timestamp = string.IsNullOrWhiteSpace(sample.Timestamp) ? DateTimeOffset.UtcNow.ToString("O") : sample.Timestamp;
        lock (_gate)
        {
            var all = LoadUnlocked();
            all.Add(sample);
            // Bound growth.
            if (all.Count > 500) all = all.Skip(all.Count - 500).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(all, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
    }

    public IReadOnlyList<MetricSample> List(int limit = 50)
    {
        lock (_gate)
        {
            return LoadUnlocked().OrderByDescending(s => s.Timestamp).Take(Math.Clamp(limit, 1, 200)).ToList();
        }
    }

    public string Summarize(int limit = 50)
    {
        var samples = List(limit);
        if (samples.Count == 0) return "No measured performance samples yet.";
        var completed = samples.Where(s => s.Completed).ToList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Measured samples: {samples.Count} (showing up to {limit})");
        sb.AppendLine($"Completed: {completed.Count}");
        if (completed.Count > 0)
        {
            sb.AppendLine($"Avg duration_ms (completed): {(int)completed.Average(s => s.DurationMs)}");
            sb.AppendLine($"Avg ops (completed): {completed.Average(s => s.Ops):0.0}");
        }
        sb.AppendLine("Recent:");
        foreach (var s in samples.Take(10))
            sb.AppendLine($"- {s.Timestamp} {s.Kind} skill={s.SkillId ?? "-"} {s.DurationMs}ms ops={s.Ops} completed={s.Completed}");
        return sb.ToString().TrimEnd();
    }

    private List<MetricSample> LoadUnlocked()
    {
        if (!File.Exists(_path)) return new List<MetricSample>();
        try
        {
            return JsonSerializer.Deserialize<List<MetricSample>>(File.ReadAllText(_path), JsonOptions) ?? new();
        }
        catch (Exception)
        {
            return new List<MetricSample>();
        }
    }
}
