using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskPilot.Core.Agent;
using DeskPilot.Core.P6.Learning;
using DeskPilot.Core.P6.Teach;
using DeskPilot.Core.Settings;

namespace DeskPilot.Views;

public partial class TeachModeWindow : Window
{
    private readonly AgentSession _session;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _refresh;
    private readonly SkillCompiler _compiler = new();

    public TeachModeWindow(AgentSession session, SettingsStore store)
    {
        InitializeComponent();
        _session = session;
        _store = store;
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _refresh.Tick += (_, _) => RefreshUi();
        _refresh.Start();
        Closed += (_, _) => _refresh.Stop();
        RefreshUi();
    }

    private TeachSession Teach => _session.P6.Teach;

    private bool TeachEnabled =>
        (_store.Current.P6Agent?.Enabled == true) && (_store.Current.P6Agent?.TeachModeEnabled == true);

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (!TeachEnabled)
        {
            MessageBox.Show(this, "Enable p6Agent.enabled and p6Agent.teachModeEnabled in Settings (Advanced), then save.", "Teach Mode");
            return;
        }
        try
        {
            var app = (AppBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "other";
            var procs = ProcessBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Teach.Start(TaskBox.Text, app, procs);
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
        RefreshUi();
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        Teach.Resume();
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

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (!TeachEnabled)
        {
            MessageBox.Show(this, "Teach Mode is disabled in settings.", "Teach Mode");
            return;
        }
        try
        {
            _session.P6.EnsureRegistry();
            var result = Teach.FinishAndCompile(_compiler);
            if (!result.Ok || result.Skill == null)
            {
                MessageBox.Show(this, "Compile failed:\n" + string.Join("\n", result.Errors), "Teach Mode");
                RefreshUi();
                return;
            }

            var register = MessageBox.Show(this,
                $"Candidate skill `{result.Skill.SkillId}` compiled ({result.Skill.Workflow.Count} steps).\n\nRegister into the skill registry? (Still candidate — not verified.)",
                "Teach Mode", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

            if (register)
            {
                var registry = _session.P6.Registry;
                if (registry == null)
                {
                    MessageBox.Show(this, "Skill registry not ready.", "Teach Mode");
                }
                else
                {
                    registry.Upsert(result.Skill);
                    MessageBox.Show(this, "Registered as candidate. Test with skill_plan / skill_run (staging ops need allowStagingSkillOps).", "Teach Mode");
                }
            }
            else
            {
                MessageBox.Show(this, "Compiled but not registered.\n" + string.Join("\n", result.Warnings), "Teach Mode");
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
        Teach.Cancel();
        RefreshUi();
    }

    private void RefreshUi()
    {
        var t = Teach;
        RecIndicator.Visibility = t.IsRecording ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = TeachEnabled
            ? $"State: {t.State} · authorized: {string.Join(", ", t.AuthorizedProcesses)}"
            : "Idle — enable p6Agent.enabled + teachModeEnabled (Settings → Advanced), then save.";

        StepList.Items.Clear();
        foreach (var s in t.Steps.Where(x => !x.Removed))
        {
            var staging = s.UntestedDesktop ? " [staging]" : "";
            StepList.Items.Add($"{s.Index}. {s.Op}{staging} — {s.Description}");
        }
    }
}
