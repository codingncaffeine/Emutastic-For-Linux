Emutastic now supports everything in the latest Dolphin core, including Triforce arcade games.

## What's New

- **Triforce arcade games**: Discs for the Triforce arcade board play through Dolphin, next to your GameCube games. Emutastic recognizes them by their contents, gives them their arcade title, box art and details, and tells you when a disc is one Dolphin cannot run yet (touch-screen games and the board's firmware update discs). Save states work, and the cabinet's settings and player cards are backed up by cloud sync.
- **Arcade controls**: *Preferences → Controls → GameCube* has a new **Triforce (Arcade)** section with **Coin**, **Test** and **Service** for each player. Each one takes a single button or a combination of two. The defaults are Back, L3 + Start and L3 + R3 on a controller, and 5, F2 and 9 on the keyboard. Below them, a short reference shows how the operator menu works: Service moves to the next line, Test selects or changes it, and the EXIT line goes back.
- **Dolphin's system data**: Emutastic now installs the data Dolphin keeps beside its core (its per-game settings, cheat support and shaders) with every Dolphin download and update. An existing install gets it on the next start. Every GameCube game now gets Dolphin's per-game fixes.

## What's Fixed

- **GameCube Z button**: With a custom controller layout, Z now reaches the game. It was being sent as the arcade Test switch.
- **GameCube options**: Removed nine GameCube settings that the Dolphin core does not have. They never changed anything.
- **Games that fail to start**: Emutastic now tells you why in a dialog instead of closing without a word.
- **Import**: An `.iso` that is a GameCube disc goes to GameCube without asking. Archives with no disc inside are no longer added as GameCube games, and arcade BIOS archives are no longer added as games.

## Requirements for Triforce games

- An up-to-date Dolphin core (*Preferences → Cores / Extras*). An older core asks you to update it.
- The Triforce boot firmware, `segaboot.gcm`, which you supply. Drop it on *Preferences → System Files*; it appears under **Triforce**, whatever the file is called. It opens the operator menu (press Test in a game), where some games need a setting changed before they will play, such as turning off a camera the cabinet had.
- RetroAchievements has no sets for arcade discs, so achievements are off for them.
