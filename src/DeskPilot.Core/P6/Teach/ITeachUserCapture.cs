namespace DeskPilot.Core.P6.Teach;

/// <summary>
/// Platform hook that records the user's own demonstration into an active <see cref="TeachSession"/>.
/// Windows: low-level mouse/keyboard + UIA. Linux: optional / no-op until implemented.
/// </summary>
public interface ITeachUserCapture : IDisposable
{
    /// <summary>Bind to the live teach session (may be idle). Capture only writes while Recording.</summary>
    void Bind(TeachSession session);

    /// <summary>Install OS hooks. Safe to call repeatedly.</summary>
    void Start();

    /// <summary>Remove OS hooks without clearing the session.</summary>
    void Stop();

    bool IsRunning { get; }
}

/// <summary>No-op capture for platforms without user-input teach hooks yet.</summary>
public sealed class NullTeachUserCapture : ITeachUserCapture
{
    public void Bind(TeachSession session) { }
    public void Start() { }
    public void Stop() { }
    public bool IsRunning => false;
    public void Dispose() { }
}
