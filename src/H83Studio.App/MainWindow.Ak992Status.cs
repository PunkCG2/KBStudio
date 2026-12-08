using System.Windows;
using System.Windows.Threading;
using H83Studio.Core;
using H83Studio.Core.Ajazz;

namespace H83Studio.App;

public partial class MainWindow
{
    // ───────────────────────── AK992 status (battery, experimental) ─────────────────────────

    // Command 0x1A is read on connect, every 60 s while connected and on demand ("Read status" in the Lighting tab).
    // Its meaning is unverified: byte 4 of the payload is shown as the battery only when it is 0..100. Any failure hides
    // the battery and is otherwise ignored, so this can never drop the AK992 connection.
    private readonly DispatcherTimer _akStatusTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private bool _akStatusBusy;

    private void InitAk992Status()
    {
        _akStatusTimer.Tick += (_, _) => _ = RefreshAk992Status();
        Ak992Light.StatusRead += ShowAk992Status;
    }

    private void StartAk992Status()
    {
        ShowAk992Status(null);
        _akStatusTimer.Start();
        _ = RefreshAk992Status();
    }

    private void StopAk992Status()
    {
        _akStatusTimer.Stop();
        ShowAk992Status(null);
    }

    private async Task RefreshAk992Status()
    {
        if (_ak is not { } dev || _akStatusBusy) return;
        _akStatusBusy = true;
        Ak992Status? status = null;
        try { status = await Task.Run(dev.ReadStatus); }
        catch (Exception) { status = null; } // refused, timed out or device gone: hide quietly
        finally { _akStatusBusy = false; }
        if (ReferenceEquals(_ak, dev)) ShowAk992Status(status);
    }

    private void ShowAk992Status(Ak992Status? status)
    {
        if (_ak is null || status?.BatteryPercent is not int pct)
        {
            BatteryText.Visibility = Visibility.Collapsed;
            BatteryText.ToolTip = null;
            return;
        }
        BatteryText.Text = L.T($"Batería: {pct} %", $"Battery: {pct} %");
        BatteryText.ToolTip = L.T(
            $"Lectura experimental (comando 0x1A, significado sin verificar).\nBytes: {status.Hex}\nLeído a las {DateTime.Now:HH:mm:ss}",
            $"Experimental reading (command 0x1A, meaning unverified).\nBytes: {status.Hex}\nRead at {DateTime.Now:HH:mm:ss}");
        BatteryText.Visibility = Visibility.Visible;
    }
}
