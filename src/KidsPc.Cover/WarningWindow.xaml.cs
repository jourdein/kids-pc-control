using System.Windows;
using System.Windows.Threading;

namespace KidsPc.Cover;

/// <summary>
/// A message at the top of the screen that does not take the keyboard from a game. It closes by itself, or
/// when clicked.
/// </summary>
public partial class WarningWindow : Window
{
    private static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(20);

    public WarningWindow(string text, string? backAt)
    {
        InitializeComponent();
        WarningText.Text = text;
        BackAtText.Text = backAt;
        BackAtText.Visibility = backAt is null ? Visibility.Collapsed : Visibility.Visible;

        SizeChanged += (_, _) =>
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + 40;
        };
        MouseDown += (_, _) => Close();

        var timer = new DispatcherTimer { Interval = ShowFor };
        timer.Tick += (_, _) => Close();
        timer.Start();
    }

    /// <summary>Shows the message on a UI thread of its own and returns once it has closed.</summary>
    public static int Run(string text, string? backAt)
    {
        int exitCode = 1;
        var ui = new Thread(() =>
        {
            try
            {
                exitCode = new Application().Run(new WarningWindow(text, backAt));
            }
            catch (Exception ex)
            {
                CoverLog.Write($"Warning failed: {ex}");
            }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        return exitCode;
    }
}
