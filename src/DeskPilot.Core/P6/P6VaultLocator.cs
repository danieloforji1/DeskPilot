using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6;

/// <summary>
/// Resolves the p6-agent-vault root from settings, environment, or common clone locations.
/// </summary>
public static class P6VaultLocator
{
    /// <summary>Preferred env keys (first match wins).</summary>
    public static readonly string[] VaultEnvKeys =
    {
        "BLOQZ_P6_VAULT",
        "P6_AGENT_VAULT",
        "DESKPILOT_P6_VAULT",
    };

    public static bool TryResolve(AppSettings settings, out string root, out string reason)
    {
        root = "";
        reason = "";
        foreach (var candidate in EnumerateConfiguredCandidates(settings))
        {
            if (TryNormalize(candidate, out var path) && LooksLikeP6Vault(path))
            {
                root = path;
                return true;
            }
        }

        reason = "No p6-agent-vault found. Clone https://github.com/danieloforji1/p6-agent-vault, set p6Agent.vaultPath, vault.path, or env BLOQZ_P6_VAULT / P6_AGENT_VAULT.";
        return false;
    }

    /// <summary>
    /// When vault paths are empty, fill <see cref="P6AgentSettings.VaultPath"/> (and optionally
    /// <see cref="VaultSettings.Path"/>) from env or filesystem discovery. Does not overwrite
    /// an explicit path. Staging-safe: discovery only locates knowledge; it never enables mutation flags.
    /// </summary>
    public static bool TryApplyDiscoveredDefaults(AppSettings settings)
    {
        settings.P6Agent ??= new P6AgentSettings();
        settings.Vault ??= new VaultSettings();
        if (!string.IsNullOrWhiteSpace(settings.P6Agent.VaultPath))
            return false;

        foreach (var candidate in EnumerateEnvCandidates().Concat(EnumerateDiscoveryCandidates()))
        {
            if (!TryNormalize(candidate, out var path) || !LooksLikeP6Vault(path)) continue;
            settings.P6Agent.VaultPath = path;
            if (string.IsNullOrWhiteSpace(settings.Vault.Path))
            {
                settings.Vault.Path = path;
                settings.Vault.Enabled = true;
            }
            return true;
        }

        return false;
    }

    public static IEnumerable<string> EnumerateConfiguredCandidates(AppSettings settings)
    {
        var p6 = settings.P6Agent ?? new P6AgentSettings();
        if (!string.IsNullOrWhiteSpace(p6.VaultPath)) yield return p6.VaultPath;
        if (!string.IsNullOrWhiteSpace(settings.Vault?.Path)) yield return settings.Vault.Path;
        foreach (var env in EnumerateEnvCandidates()) yield return env;
        foreach (var discovered in EnumerateDiscoveryCandidates()) yield return discovered;
    }

    public static IEnumerable<string> EnumerateEnvCandidates()
    {
        foreach (var key in VaultEnvKeys)
        {
            string? value;
            try { value = Environment.GetEnvironmentVariable(key); }
            catch (Exception) { continue; }
            if (!string.IsNullOrWhiteSpace(value)) yield return value;
        }
    }

    /// <summary>Filesystem guesses: sibling clones, home vaults, portable layout. No network.</summary>
    public static IEnumerable<string> EnumerateDiscoveryCandidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in DiscoveryRoots())
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (!seen.Add(path)) continue;
            yield return path;
        }
    }

    public static bool LooksLikeP6Vault(string path)
    {
        try
        {
            return File.Exists(Path.Combine(path, "INDEX.md"))
                && (File.Exists(Path.Combine(path, "AGENT_SYSTEM_PROMPT.md"))
                    || Directory.Exists(Path.Combine(path, "knowledge"))
                    || Directory.Exists(Path.Combine(path, "schemas")));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static string? LoadSystemPrompt(string vaultRoot, int maxChars = 12000)
    {
        try
        {
            var path = Path.Combine(vaultRoot, "AGENT_SYSTEM_PROMPT.md");
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            if (text.Length > maxChars) text = text[..maxChars] + "\n\n[truncated]\n";
            return text.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IEnumerable<string> DiscoveryRoots()
    {
        string? exeDir = null;
        try { exeDir = AppPaths.ExeDirectory; }
        catch (Exception) { /* ignore */ }

        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            yield return Path.Combine(exeDir, "p6-agent-vault");
            yield return Path.Combine(exeDir, "..", "p6-agent-vault");
            yield return Path.Combine(exeDir, "..", "..", "p6-agent-vault");
            yield return Path.Combine(exeDir, "vaults", "p6-agent-vault");
        }

        string? cwd = null;
        try { cwd = Directory.GetCurrentDirectory(); }
        catch (Exception) { /* ignore */ }
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            yield return Path.Combine(cwd, "p6-agent-vault");
            yield return Path.Combine(cwd, "..", "p6-agent-vault");
            yield return Path.Combine(cwd, "vaults", "p6-agent-vault");
        }

        string? home = null;
        try { home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
        catch (Exception) { /* ignore */ }
        if (!string.IsNullOrWhiteSpace(home))
        {
            yield return Path.Combine(home, "p6-agent-vault");
            yield return Path.Combine(home, "vaults", "p6-agent-vault");
            yield return Path.Combine(home, "Documents", "p6-agent-vault");
            yield return Path.Combine(home, "src", "p6-agent-vault");
            yield return Path.Combine(home, "repos", "p6-agent-vault");
        }

        // Cloud-agent / multi-repo layout used in Bloqz development environments.
        yield return "/agent/repos/p6-agent-vault";

        if (OperatingSystem.IsWindows())
            yield return @"C:\vaults\p6-agent-vault";
    }

    private static bool TryNormalize(string raw, out string full)
    {
        full = "";
        try
        {
            var p = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"').Trim());
            if (p.Length == 0) return false;
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
            return Directory.Exists(full);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
