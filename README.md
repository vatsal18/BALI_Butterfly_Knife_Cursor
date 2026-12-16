# BALI

**A kinetic, 3D butterfly-knife cursor for Windows.**

BALI is an experimental desktop interaction project that turns the ordinary pointer into a responsive articulated 3D object. The knife reacts to motion, clicking and scrolling, while Windows continues to handle the real click target.

![BALI's chrome 3D knife during a scroll trick](preview.png)

## Download

Check the [Releases](../../releases) page for the Windows installer. Version 1.2.2 adds adjustable directional motion blur for the knife and air streaks to the adaptive continuous scroll engine.

The installer is per-user; it does not require administrator privileges. This experimental release is unsigned. Do not bypass a Windows security block.

1. Exit a previous BALI version if one is running.
2. Run the setup executable and install BALI.
3. Open BALI settings and enable **Use BALI as Windows cursor**.
4. Move, click and scroll normally. The white dot is the actual click location.

Press **Ctrl + Alt + F12** (or **Ctrl + Alt + F11** if F12 is unavailable), use **Pause**, or exit via the system tray to restore the Windows pointer.

## Features

- Real 3D articulated blade and handles, rendered to a native Windows cursor.
- Motion-responsive tilt, indefinite mixed scroll tricks and speed proportional to scrolling intensity, click animation and right-click folding.
- Input intensity is measured locally; each captured trick is joined at its previous pose instead of returning to a default pose. Slow scrolls play slowly, fast scrolls accelerate, and stopping scrolls eases back to tracking.
- Optional 2× scroll boost and air streaks.
- Adjustable cursor size (44–96 px), response, gestures and startup preference.
- Adaptive bitmap framing that preserves the knife at varying sizes and angles, including during zoom.
- No visual overlay window intercepting desktop clicks. Windows owns hover, click, focus and drag.
- A separate watchdog restores the original Windows cursor scheme if the renderer or application stalls.

The standard text, resize, wait and application-specific custom cursors are preserved by design. BALI observes mouse gestures locally and does not block, replay, inject, record or transmit mouse input.

## Build from source

Requirements: Windows x64, Windows PowerShell or PowerShell 7, and the built-in .NET Framework 4.x C# compiler with WPF components. No npm packages, network access or WebView2 runtime are required for this version.

From the repository root:

```powershell
powershell -NoProfile -File .\build.ps1
```

The script builds the application, validates the native cursor creation and adaptive frame bounds, and packages and checks the single-file installer. The outputs are in `dist/`. Tests do not change the active Windows cursor or install the application.

## How it works

| File | Purpose |
| --- | --- |
| `BaliDesktop.cs` | Native cursor lifecycle, background render thread, mouse observations, hotkey, tray and watchdog |
| `BaliSettings.cs` | Settings window and local preferences |
| `MotionCursor.cs` | V21 3D motion samples, state machine, sizing and trails |
| `CursorRaster.cs` | Depth-buffered 3D chrome rendering with supersampled alpha and adaptive framing |
| `CursorPresenter.cs` | Creates native alpha-blended HCURSOR frames with the correct hotspot |
| `motion.json` | Generated 3D mesh data and retargeted animation poses |
| `Setup.cs` | Per-user installer and uninstaller |

## Validation and limitations

Version 1.2.0 adds deterministic scroll-intensity tests, 80 aligned clip boundaries at maximum scale, and a continuous mixed scrolling/movement/settling test. 

The 1.1.1 renderer passed 421,191 off-screen pose/size checks, including all 53 integer slider sizes and nine zoom levels, with 159 fully rendered extreme frames and native hotspot validation. The adaptive frame can enlarge when required. The extra-expanded frame was also rendered and its cursor handle verified.

These are local build and off-screen tests, not a certification of compatibility with every Windows version, display scale, app or cursor driver. Windows can constrain unusually large native cursor images; applications can also draw their own pointers. The native software renderer approximates the earlier WebGL chrome lighting.

## Attribution

Motion adapted from **Butterfly-Knife** by BasicModel (Sketchfab asset ID: 7ff55df1377942fcbf459525bc2469ef) under **CC BY 4.0**. The model's hand geometry was excluded; the motion was retargeted to BALI's generated chrome geometry. See [ATTRIBUTION.md](ATTRIBUTION.md).

Designed and developed as a personal interaction experiment by **Vatsal Upadhyay**.
