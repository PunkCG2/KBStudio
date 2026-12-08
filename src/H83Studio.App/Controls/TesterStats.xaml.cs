using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H83Studio.Core;
using H83Studio.Core.Tester;

namespace H83Studio.App.Controls;

/// <summary>
/// The rollover and chatter part of a key tester's side panel, plus the helpers both testers use to show chatter
/// (the log warning and the mark on the drawn key). The counting is done by <see cref="KeyTestSession{TKey}"/>.
/// </summary>
public partial class TesterStats : UserControl
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    /// <summary>Milliseconds on a monotonic clock, for <see cref="KeyTestSession{TKey}"/> timestamps.</summary>
    public static double NowMs => Clock.Elapsed.TotalMilliseconds;

    /// <summary>Raised when the user moves the chatter threshold (ms).</summary>
    public event Action<int>? ThresholdChanged;

    public TesterStats()
    {
        InitializeComponent();
        ThresholdText.Text = $"{KeyTestSession<int>.DefaultChatterMs} ms";
        ThresholdSlider.Minimum = KeyTestSession<int>.MinChatterMs;
        ThresholdSlider.Maximum = KeyTestSession<int>.MaxChatterMs;
        ThresholdSlider.Value = KeyTestSession<int>.DefaultChatterMs;
    }

    /// <summary>What the rollover count means on this keyboard.</summary>
    public string RolloverNote { get => RolloverHint.Text; set => RolloverHint.Text = value; }

    /// <summary>How precise the chatter timing is on this keyboard.</summary>
    public string ChatterNote { get => TimingNote.Text; set => TimingNote.Text = value; }

    public int Threshold => (int)ThresholdSlider.Value;

    private void ThresholdSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ThresholdText is null) return; // during InitializeComponent
        ThresholdText.Text = $"{Threshold} ms";
        ThresholdChanged?.Invoke(Threshold);
    }

    /// <summary>Shows the session's rollover and chatter counters; <paramref name="name"/> names a key.</summary>
    public void Show<TKey>(KeyTestSession<TKey> session, Func<TKey, string> name) where TKey : notnull
    {
        RolloverText.Text = L.T($"Ahora: {session.HeldCount}  ·  Máximo: {session.MaxHeld}", $"Now: {session.HeldCount}  ·  Most: {session.MaxHeld}");
        int total = session.TotalChatter, keys = session.ChatteringKeys.Count;
        if (total == 0)
        {
            ChatterText.ClearValue(TextBlock.ForegroundProperty);
            ChatterText.Text = L.T("Ningún rebote detectado.", "No chatter detected.");
            return;
        }
        var worst = session.ChatteringKeys.MaxBy(session.ChatterCount)!;
        ChatterText.SetResourceReference(TextBlock.ForegroundProperty, "ChatterBrush");
        ChatterText.Text = L.T($"{total} rebote(s) en {keys} tecla(s). Peor: {name(worst)} (×{session.ChatterCount(worst)}).",
                               $"{total} chatter event(s) on {keys} key(s). Worst: {name(worst)} (×{session.ChatterCount(worst)}).");
    }

    /// <summary>The log entry for a chatter event.</summary>
    public static ListBoxItem ChatterLogEntry(string keyName, KeyPressResult press, int thresholdMs)
    {
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        line.SetResourceReference(TextBlock.ForegroundProperty, "ChatterBrush");
        line.Text = L.T($"⚠ Rebote en {keyName}: volvió a pulsarse a los {press.GapMs:0} ms (menos de {thresholdMs} ms)",
                        $"⚠ Chatter on {keyName}: pressed again after {press.GapMs:0} ms (under {thresholdMs} ms)");
        var detail = new TextBlock
        {
            Text = $"{DateTime.Now:HH:mm:ss}  ·  " + L.T($"rebote n.º {press.ChatterCount} de esta tecla", $"chatter #{press.ChatterCount} on this key"),
            Opacity = 0.6, FontSize = 11.5, FontFamily = new FontFamily("Consolas"),
        };
        var entry = new StackPanel();
        entry.Children.Add(line);
        entry.Children.Add(detail);
        return new ListBoxItem { Content = entry, Focusable = false, Padding = new Thickness(4, 3, 4, 3) };
    }

    /// <summary>Marks a drawn key that chattered (a coloured ring and the count in its tooltip); count 0 clears the mark.</summary>
    public static void MarkChatter(Button? key, int count, string tooltip)
    {
        if (key is null) return;
        if (count == 0)
        {
            key.ClearValue(Control.BorderBrushProperty);
            key.ClearValue(Control.BorderThicknessProperty);
            key.ToolTip = tooltip;
            return;
        }
        key.SetResourceReference(Control.BorderBrushProperty, "ChatterBrush");
        key.BorderThickness = new Thickness(3);
        key.ToolTip = $"{tooltip}\n" + L.T($"Rebotes: {count}", $"Chatter: {count}");
    }
}
