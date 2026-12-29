using System.Windows;
using System.Windows.Threading;
using KidsPc.Core;

namespace KidsPc.Cover;

/// <summary>Shows what the service says on every lock window, and passes PINs to it.</summary>
internal sealed class LockScreen
{
    private readonly List<LockWindow> _windows = [];
    private readonly ServicePipe _pipe;
    private volatile CoverView _view = LockTexts.Unexplained;
    private volatile Dispatcher? _dispatcher;

    /// <param name="onServiceHeard">Called whenever the service gives a sign of life.</param>
    public LockScreen(Action onServiceHeard)
    {
        _pipe = new(view =>
        {
            onServiceHeard();
            _view = view;
            _dispatcher?.BeginInvoke(() => _windows.ForEach(w => w.Display(_view)));
        });
        _ = _pipe.RunAsync();
    }

    /// <summary>Call on the UI thread, once per monitor.</summary>
    public Window CreateWindow()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        var window = new LockWindow();
        window.Display(_view);
        window.Tried += OnTried;
        window.Closed += (_, _) => _windows.Remove(window);
        _windows.Add(window);
        return window;
    }

    /// <summary>Calls back once the UI thread has time for it.</summary>
    public void PingUi(Action onAnswer) => _dispatcher?.BeginInvoke(DispatcherPriority.Input, onAnswer);

    private async void OnTried(PinAttempt attempt)
    {
        _windows.ForEach(w => w.Checking = true);
        PinReply reply = await _pipe.TryPinAsync(attempt);
        _windows.ForEach(w => w.Display(reply));
        _windows.ForEach(w => w.Checking = false);
    }
}
