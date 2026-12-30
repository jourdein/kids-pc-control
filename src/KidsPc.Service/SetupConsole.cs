using System.Text;
using KidsPc.Core;
using KidsPc.Web;

namespace KidsPc.Service;

/// <summary>The Command Prompt window.</summary>
internal sealed class SetupConsole : ISetupConsole
{
    public bool IsInteractive => !Console.IsInputRedirected;

    public void Say(string text = "") => Console.WriteLine(text);

    public string? Ask(string question)
    {
        Console.Write(question);
        return Console.ReadLine();
    }

    public string? AskHidden(string question)
    {
        Console.Write(question);
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) typed.Length = Math.Max(0, typed.Length - 1);
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }
        Console.WriteLine();
        return typed.ToString();
    }

    /// <summary>In black on white, whatever colours the window has, or cameras may not see it.</summary>
    public void ShowQr(string text)
    {
        Encoding before = Console.OutputEncoding;
        try
        {
            Console.OutputEncoding = Encoding.UTF8; // Not every language's own code page has the half blocks.
            foreach (string line in QrText.Lines(text))
            {
                Console.Write("  ");
                Console.BackgroundColor = ConsoleColor.White;
                Console.ForegroundColor = ConsoleColor.Black;
                Console.Write(line);
                Console.ResetColor(); // Before the line ends, or the rest of the line turns white too.
                Console.WriteLine();
            }
        }
        catch (IOException)
        {
            Console.WriteLine("(The QR code cannot be shown here. Type the address instead.)");
        }
        finally
        {
            Console.ResetColor();
            Console.OutputEncoding = before;
        }
    }
}
