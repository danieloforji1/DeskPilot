using System.Text.Json;
using DeskPilot.Core.P6.Models;
using DeskPilot.Core.Settings;
using Microsoft.Data.Sqlite;

namespace DeskPilot.Core.P6.Memory;

/// <summary>Local-first SQLite + FTS5 experiential memory with schema versioning.</summary>
public sealed class SqliteMemoryStore : IMemoryStore
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _connection;
    private bool _initialized;

    public SqliteMemoryStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _path = databasePath;
    }

    public static string DefaultPath() => Path.Combine(AppPaths.LocalRoot, "p6-memory.db");

    public static string ResolvePath(P6AgentSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.MemoryDbPath))
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.MemoryDbPath.Trim().Trim('"')));
        return DefaultPath();
    }

    public int SchemaVersion { get; private set; }

    public async Task EnsureCreatedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized) return;
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            _connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = _path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
            }.ToString());
            await _connection.OpenAsync(ct).ConfigureAwait(false);

            await using (var pragma = _connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await MigrateAsync(_connection, ct).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertExperienceAsync(ExperienceRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ExperienceId)) throw new ArgumentException("experience_id required", nameof(record));
        if (record.Layer1Touch)
            throw new InvalidOperationException("Automated learning must not set layer1_touch=true.");

        ExperienceRecordValidator.ValidateOrThrow(record);
        await EnsureCreatedAsync(ct).ConfigureAwait(false);

        var json = JsonSerializer.Serialize(record, JsonOptions);
        var searchable = string.Join(' ', new[]
        {
            record.Intent,
            record.TaskType,
            record.ObservedOutcome,
            record.Lesson,
            record.FailureCategory,
            record.AttemptedStrategy,
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var conn = _connection!;
            await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            await using (var delFts = conn.CreateCommand())
            {
                delFts.Transaction = (SqliteTransaction)tx;
                delFts.CommandText = "DELETE FROM experiences_fts WHERE experience_id = $id;";
                delFts.Parameters.AddWithValue("$id", record.ExperienceId);
                await delFts.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var upsert = conn.CreateCommand())
            {
                upsert.Transaction = (SqliteTransaction)tx;
                upsert.CommandText = """
                    INSERT INTO experiences (
                      experience_id, schema_version, task_type, application, environment_id, workflow_id,
                      intent, risk_level, status, failure_category, confidence, scope, json, timestamp, created_utc)
                    VALUES (
                      $id, $sv, $tt, $app, $env, $wf, $intent, $risk, $status, $fail, $conf, $scope, $json, $ts, $created)
                    ON CONFLICT(experience_id) DO UPDATE SET
                      schema_version=excluded.schema_version,
                      task_type=excluded.task_type,
                      application=excluded.application,
                      environment_id=excluded.environment_id,
                      workflow_id=excluded.workflow_id,
                      intent=excluded.intent,
                      risk_level=excluded.risk_level,
                      status=excluded.status,
                      failure_category=excluded.failure_category,
                      confidence=excluded.confidence,
                      scope=excluded.scope,
                      json=excluded.json,
                      timestamp=excluded.timestamp;
                    """;
                upsert.Parameters.AddWithValue("$id", record.ExperienceId);
                upsert.Parameters.AddWithValue("$sv", record.SchemaVersion);
                upsert.Parameters.AddWithValue("$tt", record.TaskType);
                upsert.Parameters.AddWithValue("$app", record.Application);
                upsert.Parameters.AddWithValue("$env", (object?)record.EnvironmentId ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$wf", (object?)record.WorkflowId ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$intent", record.Intent);
                upsert.Parameters.AddWithValue("$risk", (object?)record.RiskLevel ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$status", record.Status);
                upsert.Parameters.AddWithValue("$fail", (object?)record.FailureCategory ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$conf", record.Confidence);
                upsert.Parameters.AddWithValue("$scope", (object?)record.Scope ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$json", json);
                upsert.Parameters.AddWithValue("$ts", record.Timestamp);
                upsert.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
                await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var fts = conn.CreateCommand())
            {
                fts.Transaction = (SqliteTransaction)tx;
                fts.CommandText = "INSERT INTO experiences_fts(experience_id, body) VALUES ($id, $body);";
                fts.Parameters.AddWithValue("$id", record.ExperienceId);
                fts.Parameters.AddWithValue("$body", searchable);
                await fts.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ExperienceRecord?> GetExperienceAsync(string experienceId, CancellationToken ct = default)
    {
        await EnsureCreatedAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection!.CreateCommand();
            cmd.CommandText = "SELECT json FROM experiences WHERE experience_id = $id LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", experienceId);
            var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
            return raw == null ? null : JsonSerializer.Deserialize<ExperienceRecord>(raw, JsonOptions);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<MemoryHit>> SearchAsync(MemoryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await EnsureCreatedAsync(ct).ConfigureAwait(false);
        var limit = Math.Clamp(query.Limit <= 0 ? 5 : query.Limit, 1, 25);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var where = new List<string>();
            await using var cmd = _connection!.CreateCommand();

            if (!string.IsNullOrWhiteSpace(query.TaskType))
            {
                where.Add("e.task_type = $tt");
                cmd.Parameters.AddWithValue("$tt", query.TaskType.Trim());
            }
            if (!string.IsNullOrWhiteSpace(query.Application))
            {
                where.Add("e.application = $app");
                cmd.Parameters.AddWithValue("$app", query.Application.Trim());
            }
            if (!string.IsNullOrWhiteSpace(query.EnvironmentId))
            {
                where.Add("e.environment_id = $env");
                cmd.Parameters.AddWithValue("$env", query.EnvironmentId.Trim());
            }
            if (!string.IsNullOrWhiteSpace(query.WorkflowId))
            {
                where.Add("e.workflow_id = $wf");
                cmd.Parameters.AddWithValue("$wf", query.WorkflowId.Trim());
            }
            if (!string.IsNullOrWhiteSpace(query.FailureCategory))
            {
                where.Add("e.failure_category = $fail");
                cmd.Parameters.AddWithValue("$fail", query.FailureCategory.Trim());
            }
            if (!string.IsNullOrWhiteSpace(query.Status))
            {
                where.Add("e.status = $status");
                cmd.Parameters.AddWithValue("$status", query.Status.Trim());
            }

            string from;
            string order;
            if (!string.IsNullOrWhiteSpace(query.Text))
            {
                // Deterministic FTS first; metadata filters apply afterward.
                // Use the virtual table name (not only an alias) for MATCH/bm25 — SQLite FTS5 requires it.
                from = "experiences e JOIN experiences_fts ON e.experience_id = experiences_fts.experience_id";
                where.Add("experiences_fts MATCH $q");
                cmd.Parameters.AddWithValue("$q", EscapeFts(query.Text!));
                order = "bm25(experiences_fts) ASC, e.timestamp DESC";
            }
            else
            {
                from = "experiences e";
                order = "e.timestamp DESC";
            }

            // Prefer verified/corroborated over unverified in ranking via CASE boost in score projection.
            var sql = $"""
                SELECT e.experience_id, e.task_type, e.status, e.intent, e.failure_category, e.confidence, e.timestamp, e.json
                FROM {from}
                {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")}
                ORDER BY {order}
                LIMIT $limit;
                """;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$limit", limit);

            var hits = new List<MemoryHit>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var rank = 0;
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var confidence = reader.GetString(5);
                var boost = confidence switch
                {
                    "authoritative" or "verified" => 3.0,
                    "corroborated" => 2.0,
                    "environment_specific" or "user_preference" => 1.5,
                    "candidate" or "unverified" => 1.0,
                    _ => 0.2,
                };
                string? lesson = null;
                try
                {
                    var json = reader.GetString(7);
                    var rec = JsonSerializer.Deserialize<ExperienceRecord>(json, JsonOptions);
                    lesson = rec?.Lesson;
                }
                catch (JsonException) { }

                hits.Add(new MemoryHit
                {
                    ExperienceId = reader.GetString(0),
                    TaskType = reader.GetString(1),
                    Status = reader.GetString(2),
                    Intent = reader.GetString(3),
                    FailureCategory = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Confidence = confidence,
                    Timestamp = reader.GetString(6),
                    Lesson = lesson,
                    Score = boost - (rank * 0.01),
                });
                rank++;
            }

            // Stable secondary sort: higher score first.
            return hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Timestamp).Take(limit).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection != null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
            _initialized = false;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task MigrateAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using (var createMeta = conn.CreateCommand())
        {
            createMeta.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_meta (
                  id INTEGER PRIMARY KEY CHECK (id = 1),
                  version INTEGER NOT NULL
                );
                """;
            await createMeta.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        int version;
        await using (var read = conn.CreateCommand())
        {
            read.CommandText = "SELECT version FROM schema_meta WHERE id = 1;";
            var val = await read.ExecuteScalarAsync(ct).ConfigureAwait(false);
            version = val is long l ? (int)l : val is int i ? i : 0;
        }

        if (version < 1)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS experiences (
                  experience_id TEXT PRIMARY KEY,
                  schema_version TEXT NOT NULL,
                  task_type TEXT NOT NULL,
                  application TEXT NOT NULL,
                  environment_id TEXT,
                  workflow_id TEXT,
                  intent TEXT NOT NULL,
                  risk_level TEXT,
                  status TEXT NOT NULL,
                  failure_category TEXT,
                  confidence TEXT NOT NULL,
                  scope TEXT,
                  json TEXT NOT NULL,
                  timestamp TEXT NOT NULL,
                  created_utc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_experiences_task ON experiences(task_type);
                CREATE INDEX IF NOT EXISTS ix_experiences_app ON experiences(application);
                CREATE INDEX IF NOT EXISTS ix_experiences_status ON experiences(status);
                CREATE INDEX IF NOT EXISTS ix_experiences_ts ON experiences(timestamp);
                CREATE VIRTUAL TABLE IF NOT EXISTS experiences_fts USING fts5(
                  experience_id UNINDEXED,
                  body,
                  tokenize = 'porter'
                );
                INSERT INTO schema_meta(id, version) VALUES (1, 1)
                ON CONFLICT(id) DO UPDATE SET version = excluded.version;
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            version = 1;
        }

        SchemaVersion = version;
        if (version > CurrentSchemaVersion)
            throw new InvalidOperationException($"P6 memory DB schema version {version} is newer than this Bloqz Pilot build ({CurrentSchemaVersion}).");
    }

    private static string EscapeFts(string text)
    {
        // Quote tokens for FTS5 MATCH; strip quotes and OR/AND operators from user text.
        var cleaned = text.Replace("\"", " ", StringComparison.Ordinal)
            .Replace("'", " ", StringComparison.Ordinal);
        var tokens = cleaned.Split(new[] { ' ', '\t', '\r', '\n', ',', '.', ';', ':', '/', '\\', '(', ')' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 1)
            .Take(12)
            .Select(t => "\"" + t.Replace("\"", "", StringComparison.Ordinal) + "\"");
        var joined = string.Join(" OR ", tokens);
        return string.IsNullOrWhiteSpace(joined) ? "\"_\"" : joined;
    }
}
