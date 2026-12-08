using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using H83Studio.Core;
using H83Studio.Core.Diagnostics;

namespace H83Studio.App;

/// <summary>
/// "Traza HID": the device transactions and events as they happen (the same entries as the diagnostics log, but
/// every polling command too). Entries arrive on worker threads and are queued; a timer moves them to the list.
/// </summary>
public partial class TraceWindow : Window
{
    private const int MaxLines = 2000;

    private readonly ConcurrentQueue<string> _pending = new();
    private readonly ObservableCollection<Line> _lines = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public TraceWindow()
    {
        InitializeComponent();
        Lines.ItemsSource = _lines;
        UpdateDetailedNote();
        HidTrace.Entry += OnEntry;
        _timer.Tick += (_, _) => Drain();
        _timer.Start();
        Closed += (_, _) =>
        {
            HidTrace.Entry -= OnEntry;
            _timer.Stop();
        };
        UpdateCount();
    }

    /// <summary>Runs on the thread that did the transaction: format now, show later.</summary>
    private void OnEntry(TraceEntry entry)
    {
        _pending.Enqueue(entry.Format());
        // While paused nothing is drained: keep only what the list could show anyway.
        while (_pending.Count > MaxLines && _pending.TryDequeue(out _)) { }
    }

    private void Drain()
    {
        if (PauseButton.IsChecked == true || _pending.IsEmpty)
        {
            if (PauseButton.IsChecked == true) UpdateCount();
            return;
        }
        while (_pending.TryDequeue(out var line)) _lines.Add(new Line(line));
        while (_lines.Count > MaxLines) _lines.RemoveAt(0);
        if (AutoScrollBox.IsChecked == true && _lines.Count > 0) Lines.ScrollIntoView(_lines[^1]);
        UpdateCount();
    }

    private void UpdateCount()
    {
        int waiting = _pending.Count;
        CountText.Text = PauseButton.IsChecked == true && waiting > 0
            ? L.T($"{_lines.Count} líneas · {waiting} en espera", $"{_lines.Count} lines · {waiting} waiting")
            : L.T($"{_lines.Count} líneas (máximo {MaxLines})", $"{_lines.Count} lines (at most {MaxLines})");
    }

    public void UpdateDetailedNote() =>
        DetailedNote.Text = HidTrace.Detailed
            ? L.T("Registro detallado activado: las líneas marcadas [DETALLADO] llevan los bytes de cada comando (pueden incluir texto de macros y teclas pulsadas).",
                  "Detailed log on: lines marked [DETAILED] carry the bytes of each command (they can include macro text and the keys pressed).")
            : L.T("Solo el resumen de cada comando; los bytes se muestran con «Registro detallado» (menú del engranaje).",
                  "Only a summary of each command; the bytes are shown with \"Detailed log\" (gear menu).");

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        PauseButton.Content = PauseButton.IsChecked == true ? L.T("Reanudar", "Resume") : L.T("Pausa", "Pause");
        Drain();
        UpdateCount();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _lines.Clear();
        while (_pending.TryDequeue(out _)) { }
        UpdateCount();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var selected = Lines.SelectedItems.Cast<Line>().ToHashSet();
        // SelectedItems is in click order: copy in list order instead.
        var text = selected.Count > 0
            ? string.Join(Environment.NewLine, _lines.Where(selected.Contains))
            : string.Join(Environment.NewLine, _lines);
        if (text.Length == 0) return;
        try { Clipboard.SetText(text); }
        catch (ExternalException ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>One list row. A class (not the string itself) so equal lines stay distinct for selection and scrolling.</summary>
    private sealed class Line(string text)
    {
        public override string ToString() => text;
    }
}
