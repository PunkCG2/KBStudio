using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H83Studio.Core.Keycodes;

namespace H83Studio.App.Controls;

/// <summary>
/// Search box of a key picker (H83 and AK992). The picker builds its buttons once and registers them here with their
/// search text (both languages, code name, explanation, already normalized by <see cref="PickerSearch"/>); typing only
/// shows or hides those buttons, so filtering never rebuilds the picker. Tabs with no match are hidden, an empty result
/// shows <c>emptyMessage</c>, and Esc or the × button clears the box.
/// </summary>
public sealed class PickerFilter
{
    private sealed record Group(TabItem Tab, string Title, List<(Button Button, string Text)> Keys);

    private readonly TextBox _box;
    private readonly Button _clear;
    private readonly TabControl _tabs;
    private readonly UIElement _emptyMessage;
    private readonly List<Group> _groups = [];

    public PickerFilter(TextBox box, Button clear, TabControl tabs, UIElement emptyMessage)
    {
        _box = box;
        _clear = clear;
        _tabs = tabs;
        _emptyMessage = emptyMessage;
        _box.TextChanged += (_, _) => Apply();
        _box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _box.Text.Length == 0) return;
            _box.Clear();
            e.Handled = true;
        };
        _clear.Click += (_, _) => { _box.Clear(); _box.Focus(); };
        Apply();
    }

    /// <summary>Forgets the registered tabs (call before rebuilding the picker).</summary>
    public void Clear() => _groups.Clear();

    /// <summary>Registers a picker tab: <paramref name="title"/> is its header without the count.</summary>
    public void Add(TabItem tab, string title, IEnumerable<(Button Button, string Text)> keys) =>
        _groups.Add(new Group(tab, title, keys.ToList()));

    /// <summary>Shows the keys that match the box and updates the tab headers.</summary>
    public void Apply()
    {
        var terms = PickerSearch.Terms(_box.Text);
        bool filtering = terms.Length > 0;
        bool any = false;
        foreach (var g in _groups)
        {
            int shown = 0;
            foreach (var (button, text) in g.Keys)
            {
                bool match = PickerSearch.Matches(text, terms);
                button.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) shown++;
            }
            g.Tab.Header = $"{g.Title} ({shown})";
            g.Tab.Visibility = shown > 0 || !filtering ? Visibility.Visible : Visibility.Collapsed;
            any |= shown > 0;
        }
        if (_tabs.SelectedItem is not TabItem { Visibility: Visibility.Visible })
            _tabs.SelectedItem = _groups.FirstOrDefault(g => g.Tab.Visibility == Visibility.Visible)?.Tab;

        bool nothing = filtering && !any;
        _emptyMessage.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
        _tabs.Visibility = nothing ? Visibility.Collapsed : Visibility.Visible;
        _clear.Visibility = _box.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
