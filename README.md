![Emutastic](src/Emutastic/Assets/banners%20and%20icons/emutastic-banner-scaled.png)

# Emutastic for Linux

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)

A native **Linux** port of [Emutastic](https://github.com/codingncaffeine/Emutastic) — a multi-system
emulator frontend built on **.NET 10 + Avalonia** (the original is Windows/WPF/.NET 8). Games are organized by console in a clean library interface. Emulation
is handled by [libretro](https://www.libretro.com/) cores loaded at runtime, downloaded in-app. Most come from
libretro's build servers; four are our own projects: [Midway Verdant](https://github.com/codingncaffeine/Midway-Verdant)
(the original Xbox, also shipped inside the app), [Xenia for Emutastic](https://github.com/codingncaffeine/xenia)
(the Xbox 360), [Kernal64](https://github.com/codingncaffeine/Kernal64) (the Commodore 64) and
[Tigerbyte](https://github.com/codingncaffeine/Tigerbyte) (the Tiger Game.com).

The goal is a **1:1 clone**: aesthetically and functionally identical to the Windows app, with only the
platform plumbing swapped underneath (WPF → Avalonia, Direct3D/Vulkan → OpenGL/Vulkan, WASAPI → SDL3,
and so on). The system lineups differ where a system was built and tested on one platform: Linux has the
original Xbox and the Xbox 360, Windows has the PlayStation 3.

For current status and per-release changes, see the
[releases page](https://github.com/codingncaffeine/Emutastic-For-Linux/releases).

> **Legal notice:** This project is a frontend only. It does not include, distribute, or facilitate the
> acquisition of any copyrighted software, ROM images, BIOS files, or other proprietary system files.
> You are solely responsible for ensuring you have the legal right to use any software you load.

---

## Requirements

- A modern 64-bit Linux desktop (developed on **Debian 13 / KDE Plasma**, X11 or Wayland)
- Runtime libraries (most desktops already have these; the `.deb` declares them):
  `libsdl3-0` (audio + controllers), `libegl1`/`libgl1` + Mesa drivers (game rendering),
  `ffmpeg` (recording encodes), `libx11-6` + `libfontconfig1` (UI), ICU (`libicu7x`).
  Recommended: `libvlc5` + `vlc-plugin-base` (video snap previews). For the original Xbox and the
  Xbox 360: `libvulkan1` and a GPU with a Vulkan driver (both cores draw with Vulkan)
- Original Xbox: an x86-64 CPU with hardware virtualization (Intel VT-x or AMD-V) switched on
- Xbox 360: an x86-64 CPU with AVX, and GTK 3 (`libgtk-3-0`; most desktops already have it)
- libretro core `.so` files (downloadable in-app — Preferences → Cores)
- Optional: DAT files for ROM identification (Preferences → Cores / Extras)

The published `.deb` bundles the .NET 10 runtime (self-contained), so no separate .NET install is needed.

---

## Supported Systems

<details>
<summary><strong>Over 30 systems</strong> (click to expand)</summary>

| System | Tag | Core (priority order) | BIOS |
|---|---|---|---|
| NES | NES | nestopia → quicknes → fceumm | No |
| Famicom Disk System | FDS | nestopia | `disksys.rom` |
| SNES | SNES | snes9x → bsnes | No |
| Nintendo 64 | N64 | mupen64plus_next → parallel_n64 | No |
| GameCube (+ Triforce arcade discs) | GameCube | dolphin | No (Triforce: `segaboot.gcm`) |
| Game Boy | GB | mgba → gambatte → sameboy | No |
| Game Boy Color | GBC | mgba → gambatte → sameboy | No |
| Game Boy Advance | GBA | mgba | Optional |
| Nintendo 3DS | 3DS | azahar | No |
| Nintendo DS | NDS | desmume → melonds | No |
| Virtual Boy | VirtualBoy | mednafen_vb | No |
| Genesis / Mega Drive | Genesis | genesis_plus_gx → picodrive | No |
| Sega CD / Mega CD | SegaCD | genesis_plus_gx | Region BIOS |
| Sega 32X | Sega32X | picodrive | No |
| Sega Saturn | Saturn | mednafen_saturn → kronos → yabause | Region BIOS |
| Master System | SMS | genesis_plus_gx → picodrive | No |
| Game Gear | GameGear | genesis_plus_gx | No |
| SG-1000 | SG1000 | genesis_plus_gx | No |
| Dreamcast | Dreamcast | flycast | No |
| PlayStation | PS1 | mednafen_psx_hw → mednafen_psx | Region BIOS |
| PlayStation 2 | PS2 | pcsx2 | Required |
| PSP | PSP | ppsspp | No |
| Xbox | Xbox | midway_verdant | MCPX boot ROM + flash BIOS |
| Xbox 360 | Xbox 360 | xenia_emutastic | No |
| TurboGrafx-16 | TG16 | mednafen_pce → mednafen_pce_fast | No |
| TurboGrafx-CD | TGCD | mednafen_pce → mednafen_pce_fast | `syscard3.pce` |
| Neo Geo Pocket | NGP | mednafen_ngp | No |
| Neo Geo Pocket Color | NGPC | mednafen_ngp | No |
| Neo Geo | NeoGeo | geolith | `neogeo.zip` + `aes.zip` |
| Neo Geo CD | NeoCD | geolith | `neogeo.zip` + `aes.zip` + `neocdz.zip` |
| Arcade | Arcade | fbneo + mame2003-plus | No |
| Atari 2600 | Atari2600 | stella | No |
| Atari 7800 | Atari7800 | prosystem | No |
| Atari Jaguar | Jaguar | virtualjaguar | No |
| ColecoVision | ColecoVision | gearcoleco → bluemsx | No |
| Vectrex | Vectrex | vecx | No |
| 3DO | 3DO | opera | `panafz10.bin` |
| Philips CD-i | CDi | same_cdi | No |
| Commodore 64 | C64 | kernal64 | BASIC, KERNAL + character ROMs |
| Tiger Game.com | GameCom | tigerbyte | `internal.bin`, `external.bin` |

</details>

Cores are downloaded from the **Linux** libretro build servers (`buildbot.libretro.com/nightly/linux/x86_64`)
on demand — same core lineup as upstream, as `.so` instead of `.dll`. Midway Verdant, Xenia for Emutastic,
Kernal64 and Tigerbyte come from their own GitHub releases, and update from **Preferences → Cores** the same way.

---

## BIOS Files

Place BIOS files in `~/.local/share/Emutastic/System/` (or `PortableData/System/` next to the executable
in portable mode). The app also checks each system's ROM folder.

<details>
<summary><strong>BIOS file details by system</strong></summary>

**Sega CD** — `bios_CD_U.bin` (USA), `bios_CD_E.bin` (Europe), `bios_CD_J.bin` (Japan)

**Sega Saturn** — Beetle Saturn: `sega_101.bin` (JP v1.00), `mpr-17933.bin` (JP v1.01),
`mpr-17941.bin` (USA/EU v1.01).

**PlayStation** — USA: `scph5501.bin`, `scph1001.bin`, `scph7001.bin`. Europe: `scph5502.bin`. Japan: `scph5500.bin`

**PlayStation 2** — any valid 4 MB dump in the `pcsx2/bios/` subfolder (e.g. `ps2-0230a-20080220.bin` USA, `ps2-0230e-20080220.bin` Europe, `ps2-0230j-20080220.bin` Japan)

**TurboGrafx-CD** — Any of: `syscard3.pce`, `syscard2.pce`, `syscard1.pce`

**3DO** — Any of: `panafz10.bin`, `panafz1j.bin`, `goldstar.bin`

**Famicom Disk System** — `disksys.rom`

**Triforce** (arcade discs, under GameCube) — the board's boot firmware `segaboot.gcm`; drop it on
**Preferences → System Files**, where it appears under Triforce whatever the file is called.

**Xbox** — in the `midway-verdant/` subfolder: the MCPX boot ROM (`mcpx_1.0.bin` or `mcpx_1.1.bin`) and a flash
BIOS image, both from your own console. The EEPROM and the hard-disk image are created on the first start.
**Preferences → System Files** lists the accepted files.

**Xbox 360** — none: the core runs games without the console's system software.

**Commodore 64** — in the `kernal64/` subfolder: `basic.901226-01.bin`, `kernal.901227-03.bin` and
`characters.901225-01.bin` (or the C64C's combined `64c.251913-01.bin` in place of the first two); the 1541
drive ROM for disks. **Preferences → System Files** lists them all.

</details>

---

## ROM Import

Drag and drop ROMs onto the library or use **Import ROMs**. The app detects the console from file
extension, cleans the title, and hashes the ROM. For ambiguous formats (`.chd`, `.iso`, `.cue`, `.bin`),
a SHA1 lookup against DAT files is attempted first — if no match, a console picker is shown. `.zip` is
handled by the .NET BCL; `.7z`/`.rar`/`.tar`/`.gz` via SharpCompress (no native dependency).

**Multi-disc games** are auto-bundled into a single library entry via an `.m3u` playlist.

**Xbox 360** games import as disc images (`.iso`) or as the console's download packages (the files with no
extension, such as Arcade games), named from the DATs, with covers matched by title ID. DLC and title updates
are not games: right-click a game and choose **Add-ons** to install them from files, folders or zips, or drop
them onto the game (they reach a running game at once). An existing Xenia install's profiles, saves and
add-ons can be copied over.

---

## Features

Themes (Dark / Light / OLED / Midnight + a visual editor) · automatic artwork & metadata (OpenVGDB +
libretro thumbnails, XboxUnity for Xbox 360, optional ScreenScraper) · **SDL3** controller support with analog-stick-as-D-pad ·
**RetroAchievements** (unlock toasts with a full appearance editor, hardcore mode, Achievements tab
with trophy case + activity heatmap, friends with unlock feeds + leaderboard toasts, CHD support) ·
screenshots & **gameplay recording** (x264) · **GitHub cloud sync** (below) · disc swapping
(L3 + Start) · per-game notes · game manuals (auto-download) · cheats (+ cheat database import) ·
core options · save states with screenshots · play-time tracking · **ROM hacks**
(IPS/BPS/UPS soft-patching — original ROM untouched) · **video shaders** (7 built-ins + the
downloadable libretro GLSL pack) · **bezels & Vectrex overlays** · **turbo buttons** ·
**📺 EmuTV living-room mode** (a controller-only, couch-friendly console interface for the TV that
renders ES-DE themes — [details below](#emutv--living-room-mode)) · **in-app updates** · **Xbox 360 game
data** (Xenia's compatibility list, game patches such as frame rate unlocks turned on per game under
right-click → **Patches**, and per-game settings; downloaded and updated in **Preferences → Cores / Extras**).

(Shader note: the Windows app runs the libretro *slang* pack through librashader; librashader
ships no Linux binaries, so this port runs the libretro *GLSL* pack — the same shader library —
through a built-in OpenGL preset chain.)

(See the upstream [Emutastic wiki](https://github.com/codingncaffeine/Emutastic/wiki) for per-feature
detail — behavior is intended to match. Diagnostic logs live in the `Logs/` folder of the data
directory and match the wiki's [Log Files](https://github.com/codingncaffeine/Emutastic/wiki/Log-Files)
guide, with one delta: `controller-diag.log` is in `Logs/` too, not next to the executable.)

---

## EmuTV — Living-Room Mode

<img src="src/Emutastic/Assets/banners%20and%20icons/emutv_logo.png" alt="EmuTV" width="420">

A controller-only, 10-foot front end for the couch. Open it from the library with the
**L3 + R3 + L2 + R2** chord (the same chord, held ~1.5s, quits a running game back to EmuTV).
Browse consoles and games, launch with **A**, go back with **B**, and pull up save states with
**Start** — no keyboard or mouse needed.

EmuTV renders themes built for **[EmulationStation Desktop Edition (ES-DE)](https://es-de.org/)**:
drop an ES-DE theme into your EmuTV themes folder, or download one from the built-in theme browser
(press **Y**), which pulls from the official ES-DE themes list. Carousels (including wheel layouts),
grids, text lists, game metadata, rating stars, favorite/completed badges, SVG logos, and WebP
artwork all render per the ES-DE spec (WebP/SVG decode through the bundled Skia/Svg.Skia — no extra
binaries). The bundled **EmuTV Default** theme is the known-good fallback.

Optional **SteamGridDB** hi-res box art: add a free API token in **Preferences → EmuTV** to upgrade
missing or low-res covers (your token stays on this machine).

| In EmuTV | Button |
|---|---|
| Navigate | D-pad / left stick |
| Open / play | **A** |
| Back | **B** |
| Save states | **Start** (rebindable) |
| Theme browser | **Y** (rebindable) |
| Fast-scroll the game list | **L1 / R1** |
| Exit EmuTV | **B** at the console carousel |

| In-game controller combos | Chord |
|---|---|
| Open EmuTV / quit game | **L3 + R3 + L2 + R2** (held ~1.5s) |
| Save state | hold **L3**, then **R2** |
| Load latest state | hold **L3**, then **L2** |
| Swap disc (multi-disc) | **L3 + Start** |

Rebind EmuTV's nav buttons and review every combo in **Preferences → EmuTV**. The save/load/disc
combos are rebindable per system under **Preferences → Controls**.

---

## Cloud Sync

Sign in with your GitHub account (**Preferences → Backups** — device flow, no password stored) and
this PC's battery saves, memory cards and game library are backed up to a private repository on
your account.

<details>
<summary><strong>How it works</strong> (click to expand)</summary>

Saves upload when a game session ends (or only on demand with **Sync Now**, if sync is set to
manual). The status bar shows each sync's progress.

- **One repository per PC** — every PC backs up to its own `emutastic-saves-<hostname>` repository
  and never reads another PC's saves, so a new or reinstalled machine can't overwrite progress made
  elsewhere. Signing in again on a reinstalled PC with the same hostname restores its backup.
- **Saves only** — HD texture packs, BIOS and console system files, shader caches and save states stay
  out of the backup.
- **Optional encryption** — AES-256-GCM with a passphrase you choose; restoring the backup needs the
  same passphrase.
- **Sign-in kept in your keyring** — the GitHub token and the passphrase live in your desktop
  keyring (GNOME Keyring, KWallet, or anything else speaking the Secret Service API, via libsecret).
  Without one they fall back to `config.json`, which only your user can read.

Sync activity is logged to `Logs/cloudsync.log`.

</details>

---

## Folder Layout

Follows the XDG Base Directory spec:

```
~/.config/Emutastic/             config.json
~/.local/share/Emutastic/        (or your custom data folder)
    library.db
    DATs/                        (No-Intro / Redump DATs — downloadable in-app)
    Cores/                       (libretro core .so files — downloadable in-app)
    System/                      (BIOS files; xenia-data/ = the Xbox 360 game data)
    Saves/ (SRAM; Saves/Xbox 360/xbox360/ = the Xbox 360's storage: profiles, saves, add-ons) / Save States/ / Screenshots/ / Recordings/ / Artwork/ / Manuals/ / Cheats/ / Themes/ / Logs/ / ...
```

### Installing & updating
Two release artifacts per version (built by `packaging/build-release.sh`), each bundling
a quick-start `README.txt`:
- `emutastic_<ver>_amd64.deb` — system install (`/usr/lib/emutastic`, `emutastic` on PATH,
  desktop entry). **Portable mode is not available on a .deb install** (the install dir is
  root-owned); data lives in `~/.local/share/Emutastic`.
- `Emutastic-<ver>-linux-x64.tar.gz` — self-contained; extract anywhere writable and run
  `./Emutastic`. For a fully portable setup, `touch portable.txt` beside the executable
  (details in the bundled README).

**In-app updates** (Preferences → About): the app checks the latest GitHub release and,
when newer, offers **Update Now** — tarball installs self-replace and relaunch (your
`portable.txt` and `PortableData/` are untouched); .deb installs download the package and
install it via a system authorization prompt (`pkexec dpkg -i`), then relaunch.
Development builds (run from `bin/Release`) update via `git pull` instead.

### Portable mode

Drop an empty `portable.txt` next to the executable **or** launch with `--portable`, and **everything**
lives in `PortableData/` beside the executable — config, library, saves, screenshots, recordings,
artwork, BIOS, libretro cores, and imported ROMs. Move the folder to a USB stick and run it on any
Linux PC; paths are stored relative to `PortableData/` so the install travels intact.

---

## Building

Requires the **.NET 10 SDK** and **Avalonia 12**.

Three native libraries build automatically from vendored sources via MSBuild targets:
`libwlpresent.so` (the Wayland game window — an own `xdg_toplevel` + EGL/GL presenter, the path
that hits a clean windowed 60 fps), `librcheevos.so` (RetroAchievements, pinned v11.6.0 with an
ABI-check harness), and `libchdr.so` (CHD disc images, built with CMake). Building from source
therefore needs the C toolchain + CMake + Wayland/OpenGL **development** packages:

```sh
sudo apt install build-essential pkg-config cmake libwayland-dev libegl-dev libgl-dev libx11-dev libpng-dev
```

```sh
git clone git@github.com:codingncaffeine/Emutastic-For-Linux.git
cd Emutastic-For-Linux
dotnet build src/Emutastic.slnx -c Release
```

> These `-dev` packages are **only needed to build from source** — they ship the headers the shim is
> compiled against. End users running a packaged release (`.deb` or tarball) don't need them: the
> compiled `libwlpresent.so` is bundled in the package. If the dev packages are missing the managed build
> still succeeds, but the native game window won't be produced.

---

## Credits

**Emulation** is handled by libretro cores maintained by their upstream authors — Emutastic bundles none
of them; the in-app core manager downloads them from the libretro build servers on demand. The lineup is
unchanged from upstream (Nestopia, snes9x, mGBA, Genesis Plus GX, Mednafen/Beetle, Dolphin, PPSSPP,
PCSX2 (LRPS2), Flycast, FBNeo, MAME 2003-Plus, and more) — see the upstream
[Emutastic credits](https://github.com/codingncaffeine/Emutastic#credits) for the full per-core author
list. Please support those projects directly.

Four cores are our own projects: [Midway Verdant](https://github.com/codingncaffeine/Midway-Verdant) (original
Xbox, a clean-room low-level emulator), [Xenia for Emutastic](https://github.com/codingncaffeine/xenia) (Xbox 360,
built on [Xenia Canary](https://github.com/xenia-canary/xenia-canary), BSD 3-Clause, and kept in step with it),
[Kernal64](https://github.com/codingncaffeine/Kernal64) (Commodore 64) and
[Tigerbyte](https://github.com/codingncaffeine/Tigerbyte) (Tiger Game.com). The Xbox 360 game data downloads
Xenia Canary's [compatibility list](https://github.com/xenia-canary/game-compatibility) and
[game patches](https://github.com/xenia-canary/game-patches) from their repositories.

**Frameworks & libraries** (the Linux port swaps several of the Windows ones):

| Library | Purpose | License |
|---|---|---|
| [Avalonia](https://avaloniaui.net/) | Cross-platform UI (replaces WPF) | MIT |
| [SDL3](https://www.libsdl.org/) | Audio output + controllers (replaces NAudio/WASAPI + XInput) | Zlib |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | `.7z`/`.rar`/`.tar`/`.gz` import (replaces SevenZipExtractor) | MIT |
| [Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/) | Library database | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MVVM | MIT |
| [rcheevos](https://github.com/RetroAchievements/rcheevos) | RetroAchievements client | MIT |
| [libchdr](https://github.com/rtissera/libchdr) | CHD format reader | BSD 3-Clause |
| [LibVLCSharp](https://github.com/videolan/libvlcsharp) | In-app video playback | LGPL-2.1 |
| [libretro shaders](https://github.com/libretro/glsl-shaders) | downloadable GLSL shader presets (run by a built-in GL chain) | per-shader (see repo) |

Controller illustrations from [OpenEmuControllerArt](https://github.com/kodi-game/OpenEmuControllerArt)
(BSD 3-Clause; not affiliated with OpenEmu). Bezels from [The Bezel Project](https://github.com/thebezelproject).
Xbox 360 box art from [XboxUnity](https://xboxunity.net/), the community cover database, matched by each
game's title ID.
Inspired by [OpenEmu](https://openemu.org/) for macOS. Full license texts in `NOTICES.txt`.

This is a community Linux port of [Emutastic](https://github.com/codingncaffeine/Emutastic) by the same author.

---

## License

[GNU General Public License v3.0](LICENSE)
