BALI 1.2.2 - Native kinetic cursor for Windows

Exit older BALI versions with Ctrl+Alt+F12 (or F11), or use the system tray. Run the installer to update 1.0/1.0.1 in place. No administrator rights required.

NEW: Directional motion blur follows each moving 3D part and leaves the real click dot sharp. Under Appearance, use Motion blur to toggle both knife and streak blur; the 0-100% intensity slider controls their exposure (50% default). Air streaks remain independently enabled or disabled. No blur during ordinary cursor tracking.

Scroll tricks chain continuously without returning to a default pose between clips. Playback speed follows the scroll wheel intensity: slower input means slower tricks; faster input accelerates them. Release eases out and restores normal size.

Adaptive cursor framing preserves complete knife geometry, including during full 2x scroll boost. The Windows hotspot follows the actual click point within the framed bitmap; the knife is not shrunk to fit.

No desktop overlay window. BALI generates a real alpha-blended Windows cursor from the V21 3D mesh and motion frames. Mouse clicks, hover, drag, wheel and focus are left to Windows. The small white dot is the actual hotspot. Normal Windows text, resize, wait and app-specific custom cursors are not replaced.

Settings: use the Start Menu or tray. Enable Use BALI as Windows cursor. Adjust size/response/animations. Scroll zoom is optional; the extended motion dynamically joins captured V21 tricks. The renderer runs on a separate thread. The software-rendered chrome appearance approximates the prior WebGL renderer. Windows may constrain large custom cursors, and applications can use their own cursor. 

Pause, exit or use Ctrl+Alt+F12 (or Ctrl+Alt+F11 if registered) to restore the original cursor scheme. A separate watchdog also restores the system cursors if the process or renderer stalls; start at login is optional. No mouse events are blocked or injected. Mouse coordinates are not saved.

Uninstall through Apps & features or run the installed BALI-Setup.exe --uninstall. Preferences remain. This release is unsigned; do not bypass Windows security blocks.

Motion adapted from Butterfly-Knife by BasicModel (Sketchfab asset 7ff55df1377942fcbf459525bc2469ef, CC BY 4.0). Hand geometry excluded. Model and retargeted animations from the personal BALI project.
