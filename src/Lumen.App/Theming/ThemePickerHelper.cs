using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: opens native Windows file pickers tied to the main window handle for importing and exporting .lumenskin packages.
/// </summary>
internal static class ThemePickerHelper
{
    public const string Extension = ".lumenskin";

    public static async Task<string?> PickImportFileAsync()
    {
        var handle = App.MainWindowHandle;
        if (handle == 0) return null;

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads,
            ViewMode = PickerViewMode.List,
        };
        picker.FileTypeFilter.Add(Extension);
        InitializeWithWindow.Initialize(picker, handle);

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickExportFileAsync(string suggestedFileName = "my-theme")
    {
        var handle = App.MainWindowHandle;
        if (handle == 0) return null;

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads,
            SuggestedFileName = suggestedFileName,
        };
        picker.FileTypeChoices.Add("Lumen theme", [Extension]);
        InitializeWithWindow.Initialize(picker, handle);

        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
