<img src="docs/logo.png" width="96" alt="MicDucker logo">

# MicDucker

Turns your music down while your mic is on, then brings it back.

Talk to Claude, send a WhatsApp voice message or dictate anywhere on Windows. Spotify, YouTube and anything else playing drops to 20% while the mic is open and returns to its old volume when it closes.

<img src="docs/window.png" width="710" alt="MicDucker window: a vertical fader sets the volume while the mic is on, next to lists of apps to lower and apps that trigger it">

## Install

1. Download the zip from [Releases](../../releases), or [build it](#build).
2. Put `MicDucker.exe` in a folder you will keep, such as `C:\Users\you\MicDucker`.
3. Open PowerShell in that folder and run:

   ```powershell
   .\MicDucker.exe --install
   ```

4. Open MicDucker from the Start menu.

Windows may warn about an unknown publisher because the app is not signed. The full source is here if you would rather build it yourself.

`--install` adds MicDucker to the Start menu, to Settings > Apps, and to the apps that start with Windows. It also turns off Windows' own "reduce the volume of other sounds" setting for calls, because the two together would make music far too quiet.

You need Windows 10 or 11. There is nothing else to install. So far it has only been tested on one Windows 11 PC, so please open an issue if something is off on yours.

## Use

- **Fader:** how loud music is while the mic is on. Drag it while something is playing to hear the level.
- **Lower these:** apps that get turned down.
- **When these use the mic:** apps that trigger it. Switch off any app that keeps the mic open all the time, as DaVinci Resolve does.
- **Music comes back:** how quickly the volume returns.

Closing the window leaves MicDucker running by the clock. Right-click its icon there and choose Exit to stop it.

## Good to know

- It reacts to the mic being open, not to your voice, so music stays down through pauses and for a whole call. MicDucker never records or listens to the mic.
- A call in a browser tab is lowered along with everything else in that browser. Windows gives the whole browser one volume.
- Discord, Zoom, Teams and Steam games are never lowered by default. Steam games don't trigger it either.
- If you move an app's volume yourself while it is lowered, MicDucker leaves it where you put it.
- If MicDucker crashes, or an app closes while lowered, the old volume is put back the next time both are running.
- It makes no network connections.

## Build

The C# compiler that comes with Windows is enough:

```powershell
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

| File | What it does |
|---|---|
| `src/MicDucker.cs` | Watches mic use and fades app volumes, using the Windows audio session API |
| `src/App.cs` | Window, tray icon, startup |
| `src/Window.xaml` | Window design |
| `src/make-icon.py` | Draws the logo (needs Pillow) |

## Uninstall

Use Settings > Apps > MicDucker > Uninstall, or run `MicDucker.exe --uninstall`.

## Licence

[MIT](LICENSE)
