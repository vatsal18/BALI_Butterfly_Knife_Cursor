# BALI for macOS — preview source

A native AppKit / Metal port of BALI 1.2.2 for macOS 12 and newer. Supports Intel and Apple Silicon builds on a Mac with the Apple Swift toolchain. It uses the same generated 3D knife mesh, authored V21 retargeted motion frames, click gesture, varied scroll trick sequence, adjustable motion and chrome shader design as the Windows prototype.

![Chrome knife at full scroll zoom](preview.png)

## Important differences from Windows

macOS does not provide a supported public API for a global animated replacement of every application's system cursor. This preview uses an AppKit panel with mouse input disabled, a transparent native Metal rendering layer and the actual macOS pointer left intact. The cursor remains the real click target. The visual panel does not capture, block, replay, or inject clicks, scrolling, drag events or keyboard input. Global mouse events are observed through AppKit's event monitor and are not saved or transmitted.

The application does not use private APIs, change the system cursor, hide the real pointer, modify accessibility/security settings or install a background launch agent. Screen boundaries can naturally cut off visuals extending off a physical monitor. A dynamically padded frame prevents internal clipping even at 2x size.

## Build locally on a Mac

1. Extract this source directory.
2. Have Apple's Xcode or Command Line Tools installed.
3. Open Terminal in the extracted directory and run:

```bash
bash build.sh
```

The local architecture is built automatically. For a universal app with both Apple Silicon and Intel slices:

```bash
bash build.sh --universal
```

The script compiles `dist/BALI.app`, embeds the motion data, shader and icon, uses an ad-hoc development signature, runs geometry and (when a Metal device is available) shader self-tests, and creates `dist/BALI-macOS-1.2.2.zip`.

A Developer ID signature and Apple notarization have **not** been provided. This is a preview for local development and testing. Do not disable or bypass Gatekeeper if macOS blocks a downloaded build. Official Developer ID signing and notarization are needed for normal public distribution.

## Controls

Start BALI and enable it from the menu bar or Settings. The standard macOS pointer is always available.

- Move: responsive 3D tilt.
- Single/continuous scroll: Adaptive playback with continuously mixed V21 flip variations, with optional 2x enlargement (Settings → Motion → Zoom in during scroll tricks).
- Click: click animation on a normal non-dragged click release.
- Right-click: fold.
- Cursor size: 44–96 points.
- Optional air streaks during deliberate tricks and idle animation.
- Pause or quit from the BALI menu bar item.

Trackpad scrolling can send many small pulses. BALI responds to these as observed gestures, without interrupting app scrolling. Global mouse monitoring across apps, multi-display behavior, full-screen Spaces, Retina sharpness and real Finder clicks require live macOS verification.

## GitHub build option

The included `.github/workflows/build-macos.yml` can be placed at the repository root. If combining with the Windows repository, put the Mac source and resources in a `macos/` directory and copy this workflow to the root `.github/workflows/` directory. Run **Build BALI for macOS** from the repository's Actions tab to produce a development-build archive. The workflow only runs on manual dispatch.

The Swift/Metal build, Developer ID signing and live macOS behavior have not yet been verified. The Windows-side static asset check passed 828 sampled, interpolated and click poses at maximum 96-point size and 2x zoom. The workflow and build script are provided for completing that verification.

## Attribution

Motion adapted from Butterfly-Knife by BasicModel (Sketchfab asset 7ff55df1377942fcbf459525bc2469ef), CC BY 4.0. Hand geometry excluded and motion retargeted to BALI chrome geometry.

- https://sketchfab.com/3d-models/7ff55df1377942fcbf459525bc2469ef
- https://creativecommons.org/licenses/by/4.0/

BALI is a personal interaction experiment by Vatsal Upadhyay. No separate application source license has been selected.


## Motion in 1.2.2

A motion blur switch and 0–100% intensity slider (50% default) control short, depth-correct temporal exposure of real 3D moving parts and directional feathering of air streaks. Air streak visibility remains independent, and changing blur does not affect trick playback speed. The effect grows with projected speed, disappears during normal pointer tracking, and includes dynamic frame padding. The sharp current pose remains visible.

Tricks chain indefinitely from their previous orientation. Playback speed follows scroll intensity for wheel mice and precise trackpads; stopping scrolls decelerates and returns to the ordinary tracking pose. The macOS build remains an unverified source preview until compiled and tested on a Mac.
