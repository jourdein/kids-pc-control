using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace KidsPc.Cover;

public partial class LockWindow : Window
{
    private readonly Func<TimeSpan> _remaining;

    public LockWindow(Func<TimeSpan> remaining)
    {
        _remaining = remaining;
        InitializeComponent();
        ShowRemaining();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => ShowRemaining();
        timer.Start();
        Activated += (_, _) => PinBox.Focus();
    }

    private void ShowRemaining()
    {
        int seconds = Math.Max(0, (int)Math.Ceiling(_remaining().TotalSeconds));
        Countdown.Text = $"Unlocks in {seconds} s";
    }

    private void OnPinTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsAsciiDigit);

    // Space does not raise PreviewTextInput.
    private void OnPinKeyDown(object sender, KeyEventArgs e) => e.Handled = e.Key == Key.Space;

    private void OnPinPasting(object sender, DataObjectPastingEventArgs e) => e.CancelCommand();
}
