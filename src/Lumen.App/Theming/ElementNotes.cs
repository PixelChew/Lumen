using Microsoft.UI.Xaml;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: what something looked like before a theme changed it, kept on the thing itself.
/// A table on our side forgets, because .NET drops its handle on a Windows object as soon as nothing here is using it.
/// </summary>
internal sealed class ElementNotes<TElement, TNote>(string name)
    where TElement : DependencyObject
    where TNote : class
{
    private readonly DependencyProperty _property =
        DependencyProperty.RegisterAttached("Note" + name, typeof(object), typeof(DependencyObject), new PropertyMetadata(null));

    public bool TryGetValue(TElement element, out TNote note)
    {
        note = (element.GetValue(_property) as TNote)!;
        return note is not null;
    }

    public TNote GetValue(TElement element, Func<TElement, TNote> make)
    {
        if (TryGetValue(element, out var note)) return note;
        note = make(element);
        element.SetValue(_property, note);
        return note;
    }

    public void Add(TElement element, TNote note) => element.SetValue(_property, note);
}
