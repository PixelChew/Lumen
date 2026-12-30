# Lumen

Lumen turns a Windows tablet into a touch panel for your home.

- Control Meross smart lights, on their own or in groups, with routines and schedules
- Control the media playing on a Google Cast speaker
- See the weather, and what's trending in movies and TV
- Change the look with themes

## What you need

- Windows 11, or Windows 10 version 2004 or later, on a 64-bit Intel or AMD PC or tablet
- A Meross account with your lights added
- A free [TMDB](https://www.themoviedb.org/settings/api) API key, if you want movies and TV

## Install

1. Download `Lumen-<version>-win-x64.zip` from the [latest release](https://github.com/PixelChew/Lumen/releases/latest) and unzip it.
2. Move the `Lumen` folder into your user folder.
3. Open `Lumen.exe` and follow the steps on screen.

Lumen isn't signed, so Windows may show a warning. Choose **More info**, then **Run anyway**.

Updates install overnight. You can turn that off in Lumen.

## Additional lighting providers

Experimental Tapo, Surplife and Yeelight support connects under **Settings → Lighting**. Tapo supports local Wi-Fi discovery or TP-Link Cloud sign-in, and Surplife and Yeelight are found automatically on Wi-Fi, with no IP addresses to enter. They have not been tested on real bulbs yet. [Lighting providers](docs/lighting-providers.md) says which models work and what to turn on first. Meross remains the default.

## Build

You need Windows 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and the [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) with **Desktop development with C++**.

```powershell
$env:Path += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
dotnet publish src\Lumen.App\Lumen.App.csproj -c Release -r win-x64 -p:Platform=x64 -o "$HOME\Lumen"
```

`Lumen.exe --sample --window` opens Lumen with a pretend home. Run the tests with `dotnet test` on each project in `tests`.

## Credits

This product uses the TMDB API but is not endorsed or certified by TMDB. Streaming data is from JustWatch and weather data is from [Open-Meteo](https://open-meteo.com/). Lumen isn't affiliated with Meross.

## Licence

[MIT](LICENSE)
