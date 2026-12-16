using DeskPilot.Core.Settings;

namespace DeskPilot.Core.P6;

/// <summary>Resolves the p6-agent-vault root from P6 settings or the generic vault path.</summary>
public static class P6VaultLocator
{
    public static bool TryResolve(AppSettings settings, out string root, out string reason)
    {
        root = "";
        reason = "";
        var p6 = settings.P6Agent ?? new P6AgentSettings();
        foreach (var candidate in new[] { p6.VaultPath, settings.Vault?.Path })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (TryNormalize(candidate, out var path) && LooksLikeP6Vault(path))
            {
                root = path;
                return true;
            }
        }

        reason = "No p6-agent-vault found. Set p6Agent.vaultPath (or vault.path) to a folder containing INDEX.md and AGENT_SYSTEM_PROMPT.md.";
        return false;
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
