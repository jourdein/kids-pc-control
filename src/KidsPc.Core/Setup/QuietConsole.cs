namespace KidsPc.Core;

/// <summary>A window that has gone must not keep setup from finishing or undoing what it has begun.</summary>
internal sealed class QuietConsole(ISetupConsole console) : ISetupConsole
{
    public bool IsInteractive => console.IsInteractive;

    public void Say(string text = "") => Try(() =>
    {
        console.Say(text);
        return "";
    });

    public string? Ask(string question) => Try(() => console.Ask(question));

    public string? AskHidden(string question) => Try(() => console.AskHidden(question));

    public void ShowQr(string text) => Try(() =>
    {
        console.ShowQr(text);
        return "";
    });

    private static string? Try(Func<string?> use)
    {
        try
        {
            return use();
        }
        catch (IOException)
        {
            return null; // To a question, the same as no more input.
        }
    }
}
