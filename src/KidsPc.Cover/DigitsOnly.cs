using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KidsPc.Cover;

internal static class DigitsOnly
{
    /// <summary>Lets only the digits 0 to 9 be typed, and nothing be pasted or dropped.</summary>
    public static void Apply(PasswordBox box)
    {
        box.AllowDrop = false;
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        box.PreviewKeyDown += (_, e) => e.Handled = e.Key == Key.Space; // Does not raise PreviewTextInput.
        DataObject.AddPastingHandler(box, (_, e) => e.CancelCommand());
    }
}
