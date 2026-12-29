using System.Windows;
using System.Windows.Threading;

namespace KidsPc.Cover;

/// <summary>What the 60-second trial shows.</summary>
public partial class TrialWindow : Window
{
    private readonly Func<TimeSpan> _remaining;

    public TrialWindow(Func<TimeSpan> remaining)
    {
        _remaining = remaining;
        InitializeComponent();
        DigitsOnly.Apply(PinBox);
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
}
