namespace Lumen.Presentation;

/// <summary>Runs work on the thread that draws the screen, in the order it was posted.</summary>
public interface IUiThread
{
    void Post(Action action);
}
