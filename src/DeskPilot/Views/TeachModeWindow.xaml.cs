using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskPilot.Core.Agent;
using DeskPilot.Core.P6.Learning;
using DeskPilot.Core.P6.Teach;
using DeskPilot.Core.Settings;
using DeskPilot.Desktop.Windows.Teach;

namespace DeskPilot.Views;

public partial class TeachModeWindow : Window
{
    private readonly AgentSession _session;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _refresh;
    private readonly SkillCompiler _compiler = new();
    private readonly ITeachUserCapture _capture;

    public TeachModeWindow(AgentSession session, SettingsStore store)
    {
        InitializeComponent();
        _session = session;
        _store = store;
        _capture = CreateCapture();
        _capture.Bind(Teach);
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _refresh.Tick += (_, _) => RefreshUi();
        _refresh.Start();
        Teach.Changed += OnTeachChanged;
        Closed += (_, _) =>
        {
            Teach.Changed -= OnTeachChanged;
            _refresh.Stop();
            _capture.Dispose();
        };
        RefreshUi();
    }

    private TeachSession Teach => _session.P6.Teach;

    private P6AgentSettings P6 => _store.Current.P6Agent ?? new P6AgentSettings();

    private bool TeachEnabled =>
        P6.Enabled && P6.TeachModeEnabled;

    private bool UserCaptureEnabled =>
        TeachEnabled && P6.TeachUserCaptureEnabled;

    private static ITeachUserCapture CreateCapture()
    {
        try { return new WindowsTeachUserCapture(); }
        catch { return new NullTeachUserCapture(); }
    }

    private void OnTeachChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) RefreshUi();
        else Dispatcher.BeginInvoke(RefreshUi);
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (!TeachEnabled)
        {
            MessageBox.Show(this, "Enable P6 agent and Teach Mode in Settings → P6 agent, then save.", "Teach Mode");
            return;
        }
        try
        {
            var app = (AppBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "other";
            var procs = ProcessBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Teach.Start(TaskBox.Text, app, procs);
            if (UserCaptureEnabled)
            {
                _capture.Bind(Teach);
                _capture.Start();
            }
            RefreshUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Teach Mode");
        }
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        Teach.Pause();
        // Keep hooks installed; session state blocks recording.
        RefreshUi();
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        Teach.Resume();
        if (UserCaptureEnabled && !_capture.IsRunning)
        {
            try { _capture.Start(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Teach Mode"); }
        }
        RefreshUi();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (StepList.SelectedItem is string line)
        {
            var dot = line.IndexOf('.');
            if (dot > 0 && int.TryParse(line.AsSpan(0, dot), out var index))
                Teach.RemoveStep(index);
        }
        RefreshUi();
    }

    private async void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (!TeachEnabled)
        {
            MessageBox.Show(this, "Teach Mode is disabled in settings.", "Teach Mode");
            return;
        }
        try
        {
            _capture.Stop();
            var liveSteps = Teach.LiveStepCount;
            if (liveSteps == 0)
            {
                MessageBox.Show(this,
                    "Nothing was recorded yet — the Captured steps list is empty.\n\n" +
                    "With the red light on, demonstrate the task in an authorized app (mouse clicks and typing). " +
                    "Each action should appear in Captured steps. Check process names match the app (Task Manager → Details).\n\n" +
                    "Then click Finish again.",
                    "Teach Mode");
                if (UserCaptureEnabled && Teach.State is TeachState.Recording or TeachState.Paused)
                {
                    try { _capture.Start(); } catch { /* ignore */ }
                }
                RefreshUi();
                return;
            }

            _session.P6.EnsureRegistry();
            var purpose = Teach.TaskDescription;
            var application = Teach.Application;
            var result = Teach.FinishAndCompile(_compiler);
            if (!result.Ok || result.Skill == null)
            {
                MessageBox.Show(this, "Compile failed:\n" + string.Join("\n", result.Errors), "Teach Mode");
                RefreshUi();
                return;
            }

            var skill = result.Skill;
            var notes = result.Warnings.ToList();
            var aiUsed = false;

            // Always AI-refine on Finish (Teach is rare; reuse quality matters more than a few tokens).
            StatusText.Text = "AI refining skill for reuse (captured steps only — no video)…";
            var profile = _store.Current.Profiles.FirstOrDefault(p => p.Id == _store.Current.ActiveProfileId)
                ?? _store.Current.Profiles.FirstOrDefault();
            if (profile != null)
            {
                var refiner = new SkillAiRefiner();
                var healModel = string.IsNullOrWhiteSpace(P6.SkillHealModelOverride) ? null : P6.SkillHealModelOverride;
                var refined = await refiner.TryRefineAsync(skill, purpose, application, profile, modelOverride: healModel)
                    .ConfigureAwait(true);
                if (refined.Ok && refined.Skill != null)
                {
                    skill = refined.Skill;
                    aiUsed = true;
                    notes.AddRange(refined.Warnings);
                    notes.Add(refined.Detail);
                }
                else
                    notes.Add("AI refine unavailable: " + refined.Detail + " Using deterministic compile for now.");
            }
            else
                notes.Add("AI refine unavailable: no active provider profile. Using deterministic compile.");

            var cleanup = notes.Count > 0
                ? "\n\nNotes:\n- " + string.Join("\n- ", notes.Take(10))
                : "";
            var how = aiUsed
                ? "AI refined from your captured steps (not video) so different entries can reuse {{inputs}}."
                : "Deterministic compile from captured steps (AI refine off or unavailable).";
            var register = MessageBox.Show(this,
                $"Candidate skill `{skill.SkillId}` ({skill.Workflow.Count} workflow steps).\n{how}{cleanup}\n\n" +
                "Still a candidate — not auto-verified. Register into the skill registry?",
                "Teach Mode", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

            if (register)
            {
                var registry = _session.P6.Registry;
                if (registry == null)
                    MessageBox.Show(this, "Skill registry not ready.", "Teach Mode");
                else
                {
                    registry.Upsert(skill);
                    MessageBox.Show(this, "Registered as candidate. Test with skill_plan / skill_run (staging ops need allowStagingSkillOps).", "Teach Mode");
                }
            }
            else
            {
                MessageBox.Show(this, "Compiled but not registered.\n" + string.Join("\n", notes.Take(12)), "Teach Mode");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Teach Mode");
        }
        RefreshUi();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _capture.Stop();
        Teach.Cancel();
        RefreshUi();
    }

    private void RefreshUi()
    {
        var t = Teach;
        RecIndicator.Visibility = t.IsRecording ? Visibility.Visible : Visibility.Collapsed;
        var captureNote = UserCaptureEnabled
            ? (_capture.IsRunning ? "user capture ON" : "user capture ready")
            : "user capture OFF (Settings → P6 agent)";
        StatusText.Text = TeachEnabled
            ? $"State: {t.State} · {captureNote} · authorized: {string.Join(", ", t.AuthorizedProcesses)}"
            : "Idle — enable p6Agent.enabled + teachModeEnabled (Settings → P6 agent), then save.";

        var steps = t.Steps.Where(x => !x.Removed).ToList();
        StepCountText.Text = steps.Count == 0 ? "0 steps" : $"{steps.Count} step{(steps.Count == 1 ? "" : "s")}";
        EmptyHint.Visibility = steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        StepList.Items.Clear();
        foreach (var s in steps)
        {
            var staging = s.UntestedDesktop ? " [staging]" : "";
            var src = string.IsNullOrWhiteSpace(s.SourceTool) ? "" : $" · {s.SourceTool}";
            StepList.Items.Add($"{s.Index}. {s.Op}{staging} — {s.Description}{src}");
        }
    }
}
