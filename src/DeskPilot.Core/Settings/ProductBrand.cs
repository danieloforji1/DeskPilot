namespace DeskPilot.Core.Settings;

/// <summary>
/// User-facing product branding for this fork. Internal project/assembly names and on-disk
/// folder keys remain <see cref="AppPaths.AppName"/> ("DeskPilot") for compatibility.
/// </summary>
public static class ProductBrand
{
    public const string DisplayName = "Bloqz Pilot";

    /// <summary>Upstream open-source project this fork is based on.</summary>
    public const string UpstreamDisplayName = "DeskPilot";

    public const string UpstreamRepoUrl = "https://github.com/Nitro70/DeskPilot";

    public const string ForkRepoUrl = "https://github.com/danieloforji1/DeskPilot";

    public const string VaultRepoUrl = "https://github.com/danieloforji1/p6-agent-vault";

    public const string Company = "Bloqz";

    public static string SettingsTitle => DisplayName + " settings";
    public static string ConfirmTitle => DisplayName + ": allow this action?";
    public static string ScreenshotTitle => DisplayName + ": screenshot";
    public static string StatusTitle => DisplayName + " status";
    public static string WelcomeTitle => "Welcome to " + DisplayName;
    public static string StillRunningBalloon => DisplayName + " is still running";
    public static string WorkingPrompt => DisplayName + " is working on a task. Stop it and exit?";
    public static string WantsToDoThis => DisplayName + " wants to do this";
}
