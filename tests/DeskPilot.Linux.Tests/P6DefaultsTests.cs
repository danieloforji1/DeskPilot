using DeskPilot.Core.P6;
using DeskPilot.Core.Settings;

namespace DeskPilot.Linux.Tests;

public sealed class P6DefaultsTests
{
    [Fact]
    public void CreateDefault_enables_p6_with_staging_safe_gates()
    {
        var s = SettingsStore.CreateDefault();
        Assert.True(s.P6Agent.Enabled);
        Assert.True(s.P6Agent.TeachModeEnabled);
        Assert.True(s.P6Agent.VideoLearningEnabled);
        Assert.True(s.P6Agent.PerformanceUiEnabled);
        Assert.True(s.P6Agent.SkillRunnerEnabled);
        Assert.True(s.P6Agent.UseVaultSystemPrompt);
        Assert.True(s.P6Agent.RequireScopedApprovalForMutations);
        Assert.False(s.P6Agent.AllowStagingSkillOps);
        Assert.Equal("auto", s.P6Agent.ExecutionMode);
        Assert.True(s.P6Agent.AutoExecuteRoutedSkills);
        // Global dry-run stays off so general computer-use works; mutations stay gated.
        Assert.False(s.Safety.DryRun);
    }

    [Fact]
    public void Vault_locator_prefers_explicit_path_over_env()
    {
        using var dir = new TempVault();
        var settings = new AppSettings
        {
            P6Agent = new P6AgentSettings { VaultPath = dir.Path },
        };
        Assert.True(P6VaultLocator.TryResolve(settings, out var root, out _));
        Assert.Equal(Path.GetFullPath(dir.Path), root);
    }

    [Fact]
    public void Vault_locator_reads_BLOQZ_P6_VAULT_env()
    {
        using var dir = new TempVault();
        var prev = Environment.GetEnvironmentVariable("BLOQZ_P6_VAULT");
        try
        {
            Environment.SetEnvironmentVariable("BLOQZ_P6_VAULT", dir.Path);
            var settings = new AppSettings { P6Agent = new P6AgentSettings { VaultPath = "" } };
            Assert.True(P6VaultLocator.TryResolve(settings, out var root, out _));
            Assert.Equal(Path.GetFullPath(dir.Path), root);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BLOQZ_P6_VAULT", prev);
        }
    }

    [Fact]
    public void TryApplyDiscoveredDefaults_fills_empty_vault_path_from_env()
    {
        using var dir = new TempVault();
        var prev = Environment.GetEnvironmentVariable("P6_AGENT_VAULT");
        try
        {
            Environment.SetEnvironmentVariable("P6_AGENT_VAULT", dir.Path);
            var settings = new AppSettings();
            Assert.True(P6VaultLocator.TryApplyDiscoveredDefaults(settings));
            Assert.Equal(Path.GetFullPath(dir.Path), Path.GetFullPath(settings.P6Agent.VaultPath));
            Assert.Equal(Path.GetFullPath(dir.Path), Path.GetFullPath(settings.Vault.Path));
            Assert.True(settings.Vault.Enabled);
        }
        finally
        {
            Environment.SetEnvironmentVariable("P6_AGENT_VAULT", prev);
        }
    }

    [Fact]
    public void TryApplyDiscoveredDefaults_does_not_overwrite_explicit_path()
    {
        using var dir = new TempVault();
        using var other = new TempVault();
        var prev = Environment.GetEnvironmentVariable("BLOQZ_P6_VAULT");
        try
        {
            Environment.SetEnvironmentVariable("BLOQZ_P6_VAULT", other.Path);
            var settings = new AppSettings
            {
                P6Agent = new P6AgentSettings { VaultPath = dir.Path },
            };
            Assert.False(P6VaultLocator.TryApplyDiscoveredDefaults(settings));
            Assert.Equal(dir.Path, settings.P6Agent.VaultPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BLOQZ_P6_VAULT", prev);
        }
    }

    private sealed class TempVault : IDisposable
    {
        public string Path { get; }

        public TempVault()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "p6-vault-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
            File.WriteAllText(System.IO.Path.Combine(Path, "INDEX.md"), "# vault\n");
            File.WriteAllText(System.IO.Path.Combine(Path, "AGENT_SYSTEM_PROMPT.md"), "You are a P6 specialist.\n");
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { /* best-effort */ }
        }
    }
}
