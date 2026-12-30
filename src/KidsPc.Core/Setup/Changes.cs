namespace KidsPc.Core;

/// <summary>Changes that belong together: if one fails, those before it are undone, the last one first.</summary>
internal sealed class Changes(ISetupPc pc, ISetupConsole console)
{
    private readonly Stack<(string Name, Action Undo)> _undo = [];

    /// <param name="undo">Must also cope with a change that was made only in part, or not at all.</param>
    public void Make(string name, Action change, Action? undo = null)
    {
        console.Say($"  {name}...");
        if (undo is not null)
            _undo.Push((name, undo));
        try
        {
            change();
        }
        catch (Exception e)
        {
            pc.Log($"{name} failed: {e}");
            console.Say($"This step did not work: {name}. {e.Message}");
            throw new StepFailed();
        }
    }

    /// <summary>Returns whether all of it worked.</summary>
    public bool Undo()
    {
        var all = true;
        if (_undo.Count > 0)
            console.Say("Undoing what was changed...");
        while (_undo.TryPop(out var step))
        {
            try
            {
                step.Undo();
            }
            catch (Exception e)
            {
                all = false;
                pc.Log($"Undoing \"{step.Name}\" failed: {e}");
                console.Say($"This could not be undone: {step.Name}. {e.Message}");
            }
        }
        return all;
    }

    /// <summary>The parent has already been told.</summary>
    internal sealed class StepFailed : Exception;
}
