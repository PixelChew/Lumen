using System.Collections.ObjectModel;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;

// Native AOT must know every list that is handed to a WinUI control.
// The file types of the save and open windows. Without this, exporting a backup or a theme fails.
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<string>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<ScreenViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<TileViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<Swatch>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<HourViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<LightChoice>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<DayViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<Lumen.Core.Place>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Lumen.App.Screens.LogRow>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<BulbChoice>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<GroupChoice>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<RoutineViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<RoutineIcon>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<RoutineLightChoice>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<LightAppearance>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Lumen.Core.Pick>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<WatchOptionViewModel>))]
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<GenreCardViewModel>))]
