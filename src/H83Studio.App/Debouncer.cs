using System.Windows.Threading;

namespace H83Studio.App;

/// <summary>
/// Runs an action once activity pauses: each <see cref="Kick"/> restarts the wait. Used so slider drags and colour
/// changes send one write to the keyboard instead of one per tick. UI thread only.
/// </summary>
public sealed class Debouncer
{
    private readonly DispatcherTimer _timer;

    public Debouncer(int milliseconds, Action action)
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) => { _timer.Stop(); action(); };
    }

    public void Kick()
    {
        _timer.Stop();
        _timer.Start();
    }
}
