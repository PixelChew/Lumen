using Lumen.Core;
using Lumen.Presentation;
using Microsoft.UI.Dispatching;

namespace Lumen.App.Platform;

internal sealed class UiThread(DispatcherQueue queue) : IUiThread
{
    /// <summary>
    /// An error here never reaches the app's own error handler. Windows closes Lumen on the spot with nothing in the log,
    /// so it is caught and logged, and the rest of Lumen carries on.
    /// </summary>
    public void Post(Action action) => queue.TryEnqueue(() =>
    {
        try { action(); }
        catch (Exception e) { Log.Error("App", "Error while updating the screen", e); }
    });
}
