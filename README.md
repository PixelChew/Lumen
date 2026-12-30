# Lumen

Lumen turns a Windows tablet into a control panel for a room. It is built for touch and for low powered hardware.

- Control Meross smart bulbs, on their own or in groups, with routines and schedules
- Control the music already playing on a Google Cast speaker
- See the weather, and what is trending in movies and TV
- Change the look with themes

## What you need

- A 64 bit PC or tablet with Windows 10 (version 2004 or newer) or Windows 11. Older Windows will not run it. Lumen was made on Windows 11, and Windows 10 has not yet been tried on a real device.
- For lights, a Meross account with your bulbs already added. Lumen talks to them through Meross's internet service. It is not made or endorsed by Meross.

## Install

1. Download `Lumen-<version>-win-x64.zip` from the [latest release](https://github.com/PixelChew/Lumen/releases/latest).
2. Unzip it, and move the `Lumen` folder somewhere it can stay, such as your user folder.
3. Open `Lumen.exe` and follow setup.

The files are not signed, so Windows may warn you the first time. Choose More info, then Run anyway.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/) with the MSVC x64 compiler and a Windows SDK. In PowerShell, from the folder holding the code:

```powershell
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
dotnet publish src/Lumen.App/Lumen.App.csproj -c Release -r win-x64 -p:Platform=x64 -o "$env:USERPROFILE\Lumen"
```

The first build takes a while on a slow tablet.

To look around without any devices or accounts, run `Lumen.exe --sample --window`.

Settings, saved sign-ins, themes and logs are kept in `%LOCALAPPDATA%\Lumen`, apart from the program. Sign-ins and keys are encrypted for your Windows user.

## Updates

An installed copy looks for the newest [release](https://github.com/PixelChew/Lumen/releases) of this repo, downloads it and swaps it in between 2 and 5 AM. The download is checked against GitHub's checksum first. A release with no ready-built zip is built on the device instead, which needs the tools above. If the new version does not open, the old one is put back. Changes merged into the code are not installed until they are published as a release.

This means whoever publishes releases here decides what runs on your device. If you would rather decide yourself, fork the repo and change the address in `src/Lumen.Services/Updates/GitHubSource.cs`.

A copy you built yourself does not know which release it is, so it installs the newest one the first night.

To publish a release:

1. Set the version number in `src/Lumen.App/Lumen.App.csproj`.
2. Make a draft release tagged `v` and that number, for example `v1.2.0`. Write the notes with `###` for headings and `-` for each change. Lumen shows them after it updates.
3. Run the Release action with the same tag. It builds the zip on GitHub and adds it to the draft.
4. Publish the draft.

Add `[immediate]` to the title or notes only if it has to install straight away, even while someone is using it.

## Suggestions

Lumen has a button for suggesting features. It opens an issue in this repo, so **anyone can read what is sent**. Do not include anything private. It needs a GitHub key with permission to add issues here, entered in Updates.

## Themes

Copy `themes/starter`, change what you like, and import the `theme.json` from Lumen settings, Theme.

## Movies, TV and weather

Movies and TV need your own [TMDB](https://www.themoviedb.org/settings/api) read access token. Streaming results are for Australia. This product uses the TMDB API but is not endorsed or certified by TMDB.

Weather and place search use [Open-Meteo](https://open-meteo.com/).

## Working on the code

The screens are in `src/Lumen.App`, which needs Windows, as do the updater's build and swap steps and the encryption of saved keys. Everything else avoids depending on Windows, so that a Linux version stays possible. Run the tests with `dotnet test` on each project in `tests`.

Lumen is built with Native AOT, so avoid reflection. Never log or commit a password, token, key or email address. Tests must not touch real devices or accounts.

## Licence

[MIT](LICENSE). Do what you like with it.
