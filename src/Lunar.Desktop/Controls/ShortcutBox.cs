using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Controls;

/// <summary>
/// A field that records a shortcut (ADR-0040 §3): with the keyboard in it, the keys that are pressed become the shortcut and <see cref="Command"/>
/// decides whether they are taken. Esc keeps the old keys, Tab moves on. It reads only keys that Windows sends to this field; nothing is hooked.
/// </summary>
public sealed class ShortcutBox : TextBox
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(nameof(Keys), typeof(string), typeof(ShortcutBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ShortcutBox)d).Show()));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(ShortcutBox));

    public ShortcutBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
        ContextMenu = null;
        Cursor = Cursors.Hand;
        InputMethod.SetIsInputMethodEnabled(this, false);
    }

    /// <summary>The shortcut in words, such as Ctrl+Alt+L. A recorded one is written here before <see cref="Command"/> runs.</summary>
    public string Keys
    {
        get => (string)GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Waiting for the keys. Esc then belongs to this field and not to the window.</summary>
    public bool IsRecording { get; private set; }

    /// <summary>One key with the modifiers that are held. False for the keys that are left to the window.</summary>
    internal bool Press(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Tab || (key == Key.F4 && modifiers == ModifierKeys.Alt) || (key == Key.Escape && !IsRecording))
            return false;
        if (key == Key.Escape)
        {
            Stop();
            return true;
        }

        if (IsModifier(key))
        {
            IsRecording = true;
            Text = Words(modifiers) + "…";
            return true;
        }

        IsRecording = false;
        Keys = Words(modifiers) + NameOf(key);
        if (Command?.CanExecute(null) == true)
            Command.Execute(null);
        Show();
        return true;
    }

    internal void Start()
    {
        if (!IsEnabled)
            return;
        IsRecording = true;
        Show();
    }

    internal void Stop()
    {
        IsRecording = false;
        Show();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Start();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Stop();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (IsKeyboardFocused)
            Start();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        if (Press(key, Keyboard.Modifiers))
            e.Handled = true;
        else
            base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.System)
            e.Handled = true; // letting go of Alt would open the window's menu
        if (IsRecording)
            Text = Keyboard.Modifiers == ModifierKeys.None ? Strings.Get("Settings.PressKeys") : Words(Keyboard.Modifiers) + "…";
        base.OnPreviewKeyUp(e);
    }

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    // The order and the names of ShortcutRules; what it does not accept is refused there, with a reason.
    private static string Words(ModifierKeys modifiers) =>
        (modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "")
        + (modifiers.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (modifiers.HasFlag(ModifierKeys.Windows) ? "Win+" : "");

    private static string NameOf(Key key) => key is >= Key.D0 and <= Key.D9 ? ((char)('0' + (key - Key.D0))).ToString() : key.ToString();

    private void Show() => Text = IsRecording ? Strings.Get("Settings.PressKeys") : Keys ?? string.Empty;
}
