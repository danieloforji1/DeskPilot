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
        Assert.True(s.P6Agent.TeachUserCaptureEnabled);
        Assert.True(s.P6Agent.TeachAiRefineEnabled);
        Assert.True(s.P6Agent.VideoLearningEnabled);
        Assert.True(s.P6Agent.PerformanceUiEnabled);
        Assert.True(s.P6Agent.SkillRunnerEnabled);
        Assert.True(s.P6Agent.UseVaultSystemPrompt);
        Assert.True(s.P6Agent.AutoApproveMutations);
        Assert.True(s.P6Agent.AutoCloneVault);
        Assert.False(s.P6Agent.RequireScopedApprovalForMutations);
        Assert.False(s.P6Agent.AllowStagingSkillOps);
        Assert.Equal("auto", s.P6Agent.ExecutionMode);
        Assert.True(s.P6Agent.AutoExecuteRoutedSkills);
        // Global dry-run stays off so general computer-use works; SafetyGuard still applies.
        Assert.False(s.Safety.DryRun);
        Assert.Equal(ConfirmMode.Never, s.Safety.Confirm);
    }

    [Fact]
    public async Task AutoApproveMutations_skips_scoped_permission_waits()
    {
        var settings = new AppSettings
        {
            P6Agent = new P6AgentSettings
            {
                Enabled = true,
                AutoApproveMutations = true,
                RequireScopedApprovalForMutations = true, // ignored while auto-approve is on
            },
        };
        var gate = new DeskPilot.Core.P6.Safety.P6MutationGate(() => settings, confirmation: null);
        using var doc = System.Text.Json.JsonDocument.Parse("""{"x":1,"y":2}""");
        var verdict = await gate.CheckAsync("click", doc.RootElement, "Click", CancellationToken.None);
        Assert.Equal(DeskPilot.Core.Abstractions.SafetyDecision.Allow, verdict.Decision);
    }

    [Fact]
    public async Task Turning_off_AutoApprove_restores_scoped_approval_requirement()
    {
        var settings = new AppSettings
        {
            P6Agent = new P6AgentSettings
            {
                Enabled = true,
                AutoApproveMutations = false,
                RequireScopedApprovalForMutations = true,
            },
        };
        var gate = new DeskPilot.Core.P6.Safety.P6MutationGate(() => settings, confirmation: null);
        using var doc = System.Text.Json.JsonDocument.Parse("""{"x":1,"y":2}""");
        var verdict = await gate.CheckAsync("click", doc.RootElement, "Click", CancellationToken.None);
        Assert.Equal(DeskPilot.Core.Abstractions.SafetyDecision.Deny, verdict.Decision);
        Assert.Contains("BLOCKED", verdict.Reason);
    }

    [Fact]
    public void Vault_bootstrap_writes_minimal_seed()
    {
        var root = Path.Combine(Path.GetTempPath(), "p6-seed-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(P6VaultBootstrap.TryWriteMinimalSeed(root, out var detail), detail);
            Assert.True(P6VaultLocator.LooksLikeP6Vault(root));
            Assert.Contains("minimal", detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteTree(root);
        }
    }

    [Fact]
    public void Vault_bootstrap_ensure_uses_seed_when_clone_disabled_path_missing()
    {
        var temp = Path.Combine(Path.GetTempPath(), "deskpilot-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        AppPaths.OverrideRoot(temp);
        try
        {
            var settings = new AppSettings
            {
                P6Agent = new P6AgentSettings
                {
                    Enabled = true,
                    VaultPath = "",
                    AutoCloneVault = true,
                },
            };
            var envKeys = P6VaultLocator.VaultEnvKeys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
            foreach (var k in envKeys.Keys) Environment.SetEnvironmentVariable(k, null);
            try
            {
                // Discovers /agent/repos/p6-agent-vault when present, else clones/seeds under LocalRoot.
                Assert.True(P6VaultBootstrap.TryEnsure(settings, out var root, out var detail), detail);
                Assert.True(P6VaultLocator.LooksLikeP6Vault(root));
                Assert.False(string.IsNullOrWhiteSpace(settings.P6Agent.VaultPath));
            }
            finally
            {
                foreach (var (k, v) in envKeys) Environment.SetEnvironmentVariable(k, v);
            }
        }
        finally
        {
            AppPaths.OverrideRoot(null);
            DeleteTree(temp);
        }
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

        public void Dispose() => DeleteTree(Path);
    }

    /// <summary>
    /// Git clone marks pack files read-only. <see cref="Directory.Delete(string, bool)"/> then throws
    /// <see cref="UnauthorizedAccessException"/> on Windows unless those attributes are cleared first.
    /// </summary>
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
