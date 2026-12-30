# Lumen

Lumen turns a Windows tablet into a control panel for a room. It is built for touch and for low powered hardware.

- Control Meross smart bulbs, on their own or in groups, with routines and schedules
- Control the music already playing on a Google Cast speaker
- See the weather, and what is trending in movies and TV
- Change the look with themes

## What you need

- A 64 bit PC or tablet with Windows 11, or Windows 10 version 2004 or newer. Lumen was made on Windows 11. Windows 10 has not yet been tried on a real device.
- For lights, a Meross account with your bulbs already added. Lumen talks to them through Meross's internet service. It is not made or endorsed by Meross.
- To build it, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) with the MSVC x64 compiler and a Windows SDK.

## Build and install

In PowerShell, from the folder holding the code:

```powershell
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
dotnet publish src/Lumen.App/Lumen.App.csproj -c Release -r win-x64 -p:Platform=x64 -o "$env:USERPROFILE\Lumen"
```

Then open `Lumen.exe` in the `Lumen` folder in your user folder, and follow setup. The first build takes a while on a slow tablet.

To look around without any devices or accounts, run `Lumen.exe --sample --window`.

Settings, saved sign-ins, themes and logs are kept in `%LOCALAPPDATA%\Lumen`, apart from the program. Sign-ins and keys are encrypted for your Windows user.

## Updates

An installed copy looks for the newest [release](https://github.com/PixelChew/Lumen/releases) of this repo, builds it on the device and swaps it in between 2 and 5 AM. If the new version does not open, the old one is put back. Changes merged into the code are not installed until they are published as a release.

This means whoever publishes releases here decides what runs on your device. If you would rather decide yourself, fork the repo and change the address in `src/Lumen.Services/Updates/GitHubSource.cs`.

A copy you built yourself does not know which release it is, so it installs the newest one the first night.

To publish a release:

- Tag it `v` followed by the version number in `src/Lumen.App/Lumen.App.csproj`, for example `v1.2.0`
- Write the notes with `###` for headings and `-` for each change. Lumen shows them after it updates.
- Add `[immediate]` to the title or notes only if it has to install straight away, even while someone is using it

## Suggestions

Lumen has a button for suggesting features. It opens an issue in this repo, so **anyone can read what is sent**. Do not include anything private. It needs a GitHub key with permission to add issues here, entered in Updates.

## Themes

Copy `themes/starter`, change what you like, and import the `theme.json` from Lumen settings, Theme.

## Movies, TV and weather

Movies and TV need your own [TMDB](https://www.themoviedb.org/settings/api) read access token. Streaming results are for Australia. This product uses the TMDB API but is not endorsed or certified by TMDB.

Weather and place search use [Open-Meteo](https://open-meteo.com/).

## Working on the code

The screens are in `src/Lumen.App`. Everything else is in projects that do not depend on Windows where that can be avoided. Run the tests with `dotnet test` on each project in `tests`.

Lumen is built with Native AOT, so avoid reflection. Never log or commit a password, token, key or email address. Tests must not touch real devices or accounts.

## Licence

[MIT](LICENSE). Do what you like with it.
