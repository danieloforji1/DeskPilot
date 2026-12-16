using System.IO;
using System.Windows;
using System.Windows.Controls;
using DeskPilot.Core.Agent;
using DeskPilot.Core.P6.Learning;
using DeskPilot.Core.P6.Memory;
using DeskPilot.Core.P6.Skills;
using DeskPilot.Core.Settings;
using Microsoft.Win32;

namespace DeskPilot.Views;

public partial class P6HubWindow : Window
{
    private readonly AgentSession _session;
    private readonly SettingsStore _store;
    private string? _lastVideoJobId;

    public P6HubWindow(AgentSession session, SettingsStore store)
    {
        InitializeComponent();
        _session = session;
        _store = store;
        Loaded += async (_, _) =>
        {
            await EnsureReadyAsync();
            RefreshMode();
            SkillsRefresh_Click(this, new RoutedEventArgs());
            PerfRefresh_Click(this, new RoutedEventArgs());
            VideoRefresh_Click(this, new RoutedEventArgs());
            UpdateTeachStatus();
        };
    }

    private P6AgentSettings P6 => _store.Current.P6Agent ?? new P6AgentSettings();

    private async Task EnsureReadyAsync()
    {
        try
        {
            if (P6.Enabled)
                await _session.P6.EnsureReadyAsync();
        }
        catch (Exception ex)
        {
            FooterHint.Text = "P6 runtime: " + ex.Message;
        }
    }

    private void RefreshMode()
    {
        var preferred = AgentExecutionModeFormat.Parse(P6.ExecutionMode);
        var last = _session.P6.LastModeDecision;
        ModeBanner.Text = last == null
            ? $"Preferred mode: {AgentExecutionModeFormat.Display(preferred)}"
            : $"Last: {AgentExecutionModeFormat.Display(last.Preferred)}→{AgentExecutionModeFormat.Display(last.Effective)}";
    }

    private void SkillsRefresh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _session.P6.EnsureRegistry();
            _session.P6.Registry?.Reload();
            var filter = (SkillFilter.Text ?? "").Trim();
            SkillList.Items.Clear();
            foreach (var s in _session.P6.Registry?.List() ?? Array.Empty<SkillDefinition>())
            {
                if (filter.Length > 0 &&
                    s.SkillId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    s.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                SkillList.Items.Add($"{s.SkillId}  [{s.Status}/{s.RiskLevel}]  {s.Name}");
            }
            if (SkillList.Items.Count == 0)
                SkillDetail.Text = P6.Enabled
                    ? "No skills matched. Enable P6 and restart a turn to seed builtins + staging library."
                    : "P6 agent is disabled.";
        }
        catch (Exception ex)
        {
            SkillDetail.Text = ex.Message;
        }
    }

    private void SkillFilter_Changed(object sender, TextChangedEventArgs e) => SkillsRefresh_Click(sender, e);

    private async void SkillsHeal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _session.P6.EnsureRegistry();
            var registry = _session.P6.Registry;
            if (registry == null)
            {
                MessageBox.Show(this, "Skill registry is not ready.", "Skills");
                return;
            }
            if (SkillList.SelectedItem is not string line)
            {
                MessageBox.Show(this, "Select a skill in the list first.", "Skills");
                return;
            }
            var id = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            var skill = registry.Get(id);
            if (skill == null)
            {
                MessageBox.Show(this, "Skill not found.", "Skills");
                return;
            }

            SkillDetail.Text = "Healing `" + id + "` (heuristic + AI when available)…";
            var outcome = await SkillSelfHeal.HealAsync(
                skill,
                "Hub AI clean / heal — rewrite clipboard/coord demos into allowlisted parameterized ops.",
                _store.Current,
                registry,
                register: true).ConfigureAwait(true);

            if (!outcome.Ok || outcome.Healed == null)
            {
                MessageBox.Show(this, "Heal failed:\n" + outcome.Detail, "Skills");
                SkillsRefresh_Click(sender, e);
                return;
            }

            MessageBox.Show(this,
                $"Healed skill `{outcome.Healed.SkillId}` registered.\n{outcome.Detail}\n\n" +
                "Inputs: " + string.Join(", ", outcome.Healed.Inputs.Select(i => i.Name)) +
                "\n\nDelete the old messy skill if you no longer need it.",
                "Skills");
            SkillsRefresh_Click(sender, e);
            // Select the healed skill if listed.
            for (var i = 0; i < SkillList.Items.Count; i++)
            {
                if (SkillList.Items[i] is string s && s.StartsWith(outcome.Healed.SkillId, StringComparison.Ordinal))
                {
                    SkillList.SelectedIndex = i;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Skills");
        }
    }

    private void SkillsDelete_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _session.P6.EnsureRegistry();
            var registry = _session.P6.Registry;
            if (registry == null)
            {
                MessageBox.Show(this, "Skill registry is not ready.", "Skills");
                return;
            }
            if (SkillList.SelectedItem is not string line)
            {
                MessageBox.Show(this, "Select a skill in the list first.", "Skills");
                return;
            }
            var id = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            var skill = registry.Get(id);
            if (skill == null)
            {
                MessageBox.Show(this, "Skill not found.", "Skills");
                return;
            }

            var warn = skill.SkillId.StartsWith("skill.candidate.", StringComparison.OrdinalIgnoreCase)
                ? $"Delete candidate skill `{skill.SkillId}`?\n\nThis removes it from the local registry."
                : $"Delete skill `{skill.SkillId}`?\n\nBuilt-in / staging seeds may reappear the next time the registry is seeded.";
            if (MessageBox.Show(this, warn, "Delete skill", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            if (!registry.Remove(id))
            {
                MessageBox.Show(this, "Could not delete the skill file (it may already be gone).", "Skills");
                return;
            }
            SkillDetail.Text = $"Deleted `{id}`.";
            SkillsRefresh_Click(sender, e);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Skills");
        }
    }

    private void SkillList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SkillList.SelectedItem is not string line) return;
        var id = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
        var skill = _session.P6.Registry?.Get(id);
        if (skill == null)
        {
            SkillDetail.Text = "Not found.";
            return;
        }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(skill.SkillId);
        sb.AppendLine($"{skill.Name} · {skill.Status} · {skill.RiskLevel} · {skill.Application}");
        sb.AppendLine(skill.Purpose);
        sb.AppendLine();
        sb.AppendLine("Aliases: " + string.Join(", ", skill.Aliases));
        sb.AppendLine("allows_bulk=" + skill.AllowsBulk + " mutates_schedule=" + skill.MutatesSchedule);
        sb.AppendLine();
        foreach (var step in skill.Workflow.OrderBy(s => s.Step))
            sb.AppendLine($"{step.Step}. {step.Op}{(step.UntestedDesktop ? " [staging]" : "")} — {step.Description}");
        if (skill.KnownLimitations.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Limitations:");
            foreach (var l in skill.KnownLimitations) sb.AppendLine("- " + l);
        }
        SkillDetail.Text = sb.ToString();
    }

    private void OpenTeach_Click(object sender, RoutedEventArgs e)
    {
        if (!P6.TeachModeEnabled)
        {
            MessageBox.Show(this, "Enable teachModeEnabled in Settings → Advanced.", "Teach Mode");
            return;
        }
        var win = new TeachModeWindow(_session, _store) { Owner = this };
        win.Show();
        UpdateTeachStatus();
    }

    private void UpdateTeachStatus()
    {
        var t = _session.P6.Teach;
        TeachStatus.Text = P6.TeachModeEnabled
            ? $"Teach state: {t.State} · steps={t.Steps.Count(s => !s.Removed)} · authorized={string.Join(",", t.AuthorizedProcesses)}"
            : "Teach Mode flag is off.";
    }

    private async void MemorySearch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await EnsureReadyAsync();
            var store = _session.P6.Store;
            if (store == null)
            {
                MemoryList.Items.Clear();
                MemoryList.Items.Add("Memory store not ready (enable p6Agent and run a turn).");
                return;
            }
            var q = (MemoryQueryBox.Text ?? "").Trim();
            var hits = await store.SearchAsync(new MemoryQuery { Text = q.Length == 0 ? null : q, Limit = 30 });
            MemoryList.Items.Clear();
            if (hits.Count == 0)
            {
                MemoryList.Items.Add(q.Length == 0 ? "No experiences stored yet." : "No matches.");
                return;
            }
            foreach (var h in hits)
            {
                MemoryList.Items.Add($"{h.ExperienceId} [{h.Status}/{h.Confidence}] {h.Intent}");
                if (!string.IsNullOrWhiteSpace(h.Lesson))
                    MemoryList.Items.Add("    lesson: " + h.Lesson);
            }
        }
        catch (Exception ex)
        {
            MemoryList.Items.Clear();
            MemoryList.Items.Add(ex.Message);
        }
    }

    private void PerfRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!P6.PerformanceUiEnabled)
        {
            PerfText.Text = "Performance UI is disabled (p6Agent.performanceUiEnabled).\n\nNo fabricated metrics are shown.";
            return;
        }
        var summary = _session.P6.Performance.Summarize(100);
        PerfText.Text = string.IsNullOrWhiteSpace(summary)
            ? "No measured performance samples yet."
            : summary;
    }

    private void VideoBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select local recording",
            Filter = "Media|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.wav;*.mp3|All files|*.*",
        };
        if (dlg.ShowDialog(this) == true)
            VideoPath.Text = dlg.FileName;
    }

    private void VideoRegister_Click(object sender, RoutedEventArgs e)
    {
        if (!P6.VideoLearningEnabled)
        {
            MessageBox.Show(this, "Enable videoLearningEnabled in Settings → Advanced.", "Video");
            return;
        }
        try
        {
            var path = VideoPath.Text?.Trim() ?? "";
            if (path.Length == 0 || !File.Exists(path))
            {
                MessageBox.Show(this, "Choose an existing local recording path.", "Video");
                return;
            }
            var job = _session.P6.Video.Register(
                VideoTitle.Text?.Trim() ?? "Recording",
                authorizedByUser: true,
                localPath: path,
                provenanceNotes: "Authorized local ingest via P6 Hub");
            _lastVideoJobId = job.JobId;
            VideoLog.Text = $"Registered {job.JobId}\nstage={job.Stage}\nsha256={job.MediaSha256}\n" +
                            string.Join("\n", job.Notes.TakeLast(6));
        }
        catch (Exception ex)
        {
            VideoLog.Text = ex.Message;
        }
    }

    private void VideoPipeline_Click(object sender, RoutedEventArgs e)
    {
        if (!P6.VideoLearningEnabled)
        {
            MessageBox.Show(this, "Enable videoLearningEnabled in Settings → Advanced.", "Video");
            return;
        }
        try
        {
            _session.P6.EnsureRegistry();
            var id = _lastVideoJobId ?? _session.P6.Video.List().FirstOrDefault()?.JobId;
            if (string.IsNullOrWhiteSpace(id))
            {
                MessageBox.Show(this, "Register a job first.", "Video");
                return;
            }
            var job = _session.P6.Video.RunPipeline(id!, emitCandidateSkill: true, registry: _session.P6.Registry);
            VideoLog.Text = $"Pipeline {job.JobId}\nstage={job.Stage}\ncandidate={job.CandidateSkillId ?? "(none)"}\n\n" +
                            string.Join("\n", job.Notes.TakeLast(10));
            SkillsRefresh_Click(sender, e);
        }
        catch (Exception ex)
        {
            VideoLog.Text = ex.Message;
        }
    }

    private void VideoRefresh_Click(object sender, RoutedEventArgs e)
    {
        var jobs = _session.P6.Video.List();
        if (jobs.Count == 0)
        {
            VideoLog.Text = P6.VideoLearningEnabled
                ? "No video jobs yet."
                : "Video Learning flag is off.";
            return;
        }
        VideoLog.Text = string.Join("\n", jobs.Select(j => $"{j.JobId} [{j.Stage}] {j.Title}"));
        _lastVideoJobId ??= jobs[0].JobId;
    }
}
