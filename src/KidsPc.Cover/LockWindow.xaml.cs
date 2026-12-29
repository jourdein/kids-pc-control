using System.Globalization;
using System.Windows;
using System.Windows.Input;
using KidsPc.Core;

namespace KidsPc.Cover;

/// <summary>The lock screen on one monitor.</summary>
public partial class LockWindow : Window
{
    private const int PinLength = 6;

    private CoverView _view = LockTexts.Unexplained;
    private bool _checking;

    public LockWindow()
    {
        InitializeComponent();
        DigitsOnly.Apply(PinBox);
        Activated += (_, _) => PinBox.Focus();
        Display(_view);
    }

    /// <summary>Raised when a button is pressed with a whole PIN in the box.</summary>
    public event Action<PinAttempt>? Tried;

    /// <summary>True while a PIN is being checked, so that it is not sent twice.</summary>
    public bool Checking
    {
        set
        {
            _checking = value;
            EnableButtons();
        }
    }

    public void Display(CoverView view)
    {
        bool wasPaused = _view.PinPausedUntil is not null;
        _view = view;
        TitleText.Text = view.Title;
        BackAtText.Text = view.BackAt ?? "";
        PinPanel.Visibility = view.CanEnterPin ? Visibility.Visible : Visibility.Collapsed;

        if (view.PinPausedUntil is { } until) ShowMessage(LockTexts.PausedUntil(until));
        else if (wasPaused) ShowMessage("");

        bool canType = view.CanEnterPin && view.PinPausedUntil is null;
        bool canTypeAgain = canType && !PinBox.IsEnabled;
        PinBox.IsEnabled = canType;
        // It lost the keyboard when it was disabled. Only one monitor can have the keyboard; on the others the box
        // is ready for when the window is activated.
        if (canTypeAgain && IsActive) PinBox.Focus();
        else if (canTypeAgain) FocusManager.SetFocusedElement(this, PinBox);
        EnableButtons();
    }

    public void Display(PinReply reply) => ShowMessage(LockTexts.ForReply(reply));

    private void ShowMessage(string text) => Message.Text = text.Length == 0 ? " " : text;

    private void EnableButtons() =>
        UnlockButtons.IsEnabled = PinBox.IsEnabled && !_checking && PinBox.Password.Length == PinLength;

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        // Typing replaces the last answer. Clearing the box after a try does not.
        if (PinBox.Password.Length > 0) ShowMessage("");
        EnableButtons();
    }

    private void OnUnlockClick(object sender, RoutedEventArgs e)
    {
        // "Next break" has no tag.
        int? minutes = ((FrameworkElement)sender).Tag is string tag ? int.Parse(tag, CultureInfo.InvariantCulture) : null;
        var attempt = new PinAttempt(PinBox.Password, minutes);
        PinBox.Clear();
        PinBox.Focus();
        Tried?.Invoke(attempt);
    }
}
