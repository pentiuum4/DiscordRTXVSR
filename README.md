# DiscordRTXVSR

Enables **NVIDIA RTX Video Super Resolution** for streams in the Discord desktop app.

[Download](https://github.com/pentiuum4/DiscordRTXVSR/releases/latest)

![DiscordRTXVSR window](docs/window-en.png)

Discord's engine supports RTX VSR, but ships with it turned off (the `NvidiaVpSuperResolution` feature). That is why RTX HDR can work on a stream while Super Resolution stays "Inactive" in the NVIDIA App. This mod turns the feature on when Discord starts. The upscaling itself is done by your NVIDIA driver.

## Requirements

- Windows 10 or 11 and an NVIDIA RTX graphics card. There is no Linux or macOS version: RTX VSR works through the NVIDIA driver for Windows
- Hardware acceleration enabled in Discord
- NVIDIA App → System → Video → RTX Video Enhancement → **Super Resolution: On**

## Install

Pick **one** way.

### Program (plain Discord, Vencord)

1. Download the ZIP from Releases, unpack it, run `DiscordRTXVSR-Setup.exe` and press **Install**.
2. Turn on the switch. If Discord is running, the program asks you to quit it from the tray and then starts it again.

The program also checks your graphics card, NVIDIA settings and Discord, and tells you what is missing. To remove it, use Windows Settings → Apps. The mod is turned off as well.

The file is not signed, so Windows SmartScreen may warn about an unknown publisher. You can build it yourself with `build.ps1`, nothing has to be installed for that.

### BetterDiscord plugin

1. Download `DiscordRTXVSR.plugin.js` from Releases and put it into the BetterDiscord plugins folder.
2. Enable it in Settings → Plugins and restart Discord when asked.

To remove it, disable the plugin and restart Discord.

## Languages

The program follows the Windows language and has a language menu: English, Русский, Українська, Deutsch, Français, Español, Português (Brasil), Italiano, Polski, Türkçe, Nederlands, Čeština, 日本語, 한국어, 简体中文, 繁體中文, Tiếng Việt, Bahasa Indonesia.

The translations were not checked by native speakers, corrections are welcome. Each language is one file in `lang`. To add one, copy `lang/en.json`, translate it and run `build.ps1`.

## Check that it works

Turn on the status indicator in the NVIDIA App's Super Resolution settings and open a stream **full screen**. An `RTX VSR` badge appears in the corner. VSR only works when the picture is shown larger than the stream itself, for example 720p on a 1440p monitor. A 1440p stream on a 1440p monitor is not upscaled.

## Good to know

- VSR uses extra GPU power.
- The new Discord client (Phoenix, written in Rust) is not supported, it uses a different engine.
- If it stops working after a Discord update, open the program and turn the switch on again. With the plugin, just restart Discord once more.
- The program changes `app.asar` in Discord's `resources` folder, and the plugin changes `resources/app/index.js`. Both undo their change when removed.
- Modifying the Discord client is against Discord's Terms of Service. Use at your own risk.
- Not affiliated with Discord or NVIDIA.
