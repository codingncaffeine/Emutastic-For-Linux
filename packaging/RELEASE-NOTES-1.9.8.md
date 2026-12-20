The Xbox 360 arrives in Emutastic, run by Xenia for Emutastic: our core built on Xenia Canary, made for Emutastic and released alongside it.

## What's New

- **Xbox 360** — The Xbox 360 in the sidebar, in the same group as the original Xbox. Games run on [Xenia for Emutastic](https://github.com/codingncaffeine/xenia), downloaded from *Preferences → Cores* (also in *Download All Recommended*) and updated like any other core. Disc images and the console's download packages import like any other console, named from the DATs, with covers matched by title ID.
- **Add-ons** — Right-click an Xbox 360 game and choose *Add-ons* to install DLC and title updates from files, folders or zips, or drop them onto the game. An add-on installed while the game runs reaches it at once.
- **Patches and compatibility** — Right-click a game and choose *Patches* to see Xenia's game patches for it, such as frame rate unlocks, each off until you turn it on, and the game's state in Xenia's compatibility list. They come with the Xbox 360 game data, kept up to date from *Preferences → Cores / Extras*.
- **Profile and saves** — Name your console profile on the first start. Game saves back up with cloud sync, and profiles, saves and add-ons can be copied over from an existing Xenia install.
- **Four controllers** — Four players with analog triggers and rumble.
- **Achievements and notices** — Xbox 360 achievement unlocks show in the bottom bar, along with "Building shader cache..." while new shaders compile and a hint when a game runs below full speed.
- **Internal resolution** — 1x, 2x or 3x in the core options and the in-game overlay, applied on the next start.

## What's Fixed

- **Recording at high resolutions** — Large pictures are encoded while you play, recordings play at real speed with the sound in sync, and recording no longer slows the game. The GPU's video encoder is used when it works on your machine, otherwise x264.
- **Recording and screenshot folders** — The folders chosen in *Preferences* apply from startup.
- **When a game stops unexpectedly** — The bottom bar says why, and the log keeps the graphics driver's errors for a bug report.
- **Core messages** — Messages from cores show in the bottom bar.
- **Rumble on players 2-4** — Both motors work for every player.
- **Imports on a busy library** — Hashing and artwork no longer fail while the database is busy, and a recognized game keeps its recognized name.
- **Disabled buttons** — They look disabled in every theme.

## Known Issues

- As with other downloaded cores, the Xbox 360 core's options appear in *Preferences → Core Options* after you run an Xbox 360 game for the first time. The fix is already committed and comes in the next release.
- A few demanding Xbox 360 games can make the graphics driver stop responding on some GPUs; the game then stops and says so. Some games show a long blank screen on their first start.

## Requirements for the Xbox 360

An x86-64 CPU with AVX, a GPU with a Vulkan driver, and GTK 3 installed (most desktops have it).
