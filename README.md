<img src="docs/logo.png" width="96" alt="MicDucker logo">

# MicDucker

Turns your music down while your mic is on, or only while you speak, then brings it back.

Talk to Claude, send a WhatsApp voice message or dictate anywhere on Windows. Spotify, YouTube and anything else playing drops to 20% while the mic is open and returns to its old volume when it closes.

## New in 1.2: lower music only when you speak

On a long call the mic stays open the whole time, so your music used to stay down the whole time too. Set **Lower music** to **When I speak** and it only drops while you are talking. When you stop, it comes back, even if someone else on the call is still going.

It learns how loud your room is and ignores that, along with most typing. The old behaviour is still there as **While mic is on**.

<img src="docs/window.png" width="710" alt="MicDucker window: a vertical fader sets the lowered volume, next to lists of apps to lower and apps that trigger it. Lower music is set to When I speak">

## Install

1. Download the zip from [Releases](../../releases), or [build it](#build).
2. Put `MicDucker.exe` in a folder you will keep, such as `C:\Users\you\MicDucker`.
3. Open PowerShell in that folder and run:

   ```powershell
   .\MicDucker.exe --install
   ```

4. Open MicDucker from the Start menu.

To update, exit MicDucker, replace `MicDucker.exe` with the new one and open it again.

Windows may warn about an unknown publisher because the app is not signed. The full source is here if you would rather build it yourself.

`--install` adds MicDucker to the Start menu, to Settings > Apps, and to the apps that start with Windows. It also turns off Windows' own "reduce the volume of other sounds" setting for calls, because the two together would make music far too quiet.

You need Windows 10 or 11. There is nothing else to install. So far it has only been tested on one Windows 11 PC, so please open an issue if something is off on yours.

## Use

- **Fader:** how loud music is while it is lowered. Drag it while something is playing to hear the level.
- **Lower these:** apps that get turned down.
- **When these use the mic:** apps that trigger it. Switch off any app that keeps the mic open all the time, as DaVinci Resolve does.
- **Lower music:** the whole time the mic is on, or only when you speak.
- **Music comes back:** how quickly the volume fades back in. On **Normal** it is fully back about 2 seconds after you stop talking, so it stays down through short pauses. **Fast** takes about 1 second and **Slow** about 3.5.

Closing the window leaves MicDucker running by the clock. Right-click its icon there and choose Exit to stop it.

## Good to know

- MicDucker never records you. In **When I speak** it reads one number from Windows, how loud the mic is right now. In **While mic is on** it only checks whether the mic is open.
- **When I speak** goes by loudness, so a cough or a loud noise near the mic can lower the music too. A new steady noise, such as a fan, can lower it for several seconds until MicDucker learns it is background.
- Muting yourself inside a call app may not stop it, because many apps keep the mic open while muted.
- **When I speak** works best with headphones. With speakers, the mic also hears your music.
- If noise lowers the music too easily, raise `VoiceMargin` in `settings.ini` and restart MicDucker. If it misses you, lower it.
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
| `src/MicDucker.cs` | Watches the mic and fades app volumes, using the Windows audio session API |
| `src/App.cs` | Window, tray icon, startup |
| `src/Window.xaml` | Window design |
| `src/make-icon.py` | Draws the logo (needs Pillow) |

## Uninstall

Use Settings > Apps > MicDucker > Uninstall, or run `MicDucker.exe --uninstall`.

## Licence

[MIT](LICENSE)
