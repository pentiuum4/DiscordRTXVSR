# DiscordRTXVSR

Enables **NVIDIA RTX Video Super Resolution** for streams in the Discord desktop app.

[Русская версия](#русский) · [Download](https://github.com/pentiuum4/DiscordRTXVSR/releases/latest)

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

---

## Русский

[Скачать](https://github.com/pentiuum4/DiscordRTXVSR/releases/latest)

![Окно DiscordRTXVSR](docs/window-ru.png)

Включает **NVIDIA RTX Video Super Resolution** на стримах в приложении Discord.

Движок Discord умеет RTX VSR, но эта функция в нём выключена (`NvidiaVpSuperResolution`). Поэтому RTX HDR на стриме может работать, а Super Resolution в NVIDIA App остаётся «Неактивно». Мод включает её при запуске Discord. Само улучшение картинки делает драйвер NVIDIA.

### Что нужно

- Windows 10 или 11 и видеокарта NVIDIA RTX. Версии для Linux и macOS нет: RTX VSR работает через драйвер NVIDIA для Windows
- Включённое аппаратное ускорение в Discord
- NVIDIA App → Система → Видео → Улучшение видео RTX → **Super Resolution: Вкл.**

### Установка

Выбери **один** способ.

**Программа (обычный Discord, Vencord)**

1. Скачай ZIP из Releases, распакуй, запусти `DiscordRTXVSR-Setup.exe` и нажми **Установить**.
2. Включи переключатель. Если Discord запущен, программа попросит закрыть его через трей и потом сама откроет снова.

Программа также проверяет видеокарту, настройки NVIDIA и Discord и подсказывает, чего не хватает. Удаляется через Параметры Windows → Приложения, мод при этом тоже выключается.

Файл не подписан, поэтому Windows SmartScreen может предупредить о неизвестном издателе. Его можно собрать самому через `build.ps1`, ничего ставить для этого не нужно.

**Плагин для BetterDiscord**

1. Скачай `DiscordRTXVSR.plugin.js` из Releases и положи в папку плагинов BetterDiscord.
2. Включи его в настройках и согласись на перезапуск Discord.

Удаление: выключи плагин и перезапусти Discord.

### Языки

Программа берёт язык Windows, поменять его можно в меню в окне. Всего 18 языков, каждый лежит отдельным файлом в папке `lang`. Носители языков переводы не проверяли, исправления приветствуются. Чтобы добавить язык, скопируй `lang/en.json`, переведи и запусти `build.ps1`.

### Как проверить

Включи индикатор состояния в настройках Super Resolution в NVIDIA App и открой стрим **на весь экран**. В углу появится значок `RTX VSR`. VSR работает, только когда картинка на экране больше самого стрима, например 720p на мониторе 1440p. Стрим 1440p на мониторе 1440p не увеличивается.

### Важно

- VSR дополнительно нагружает видеокарту.
- Новый Discord (Phoenix, на Rust) не поддерживается: у него другой движок.
- Если после обновления Discord перестало работать, открой программу и снова включи переключатель. С плагином достаточно ещё раз перезапустить Discord.
- Программа меняет `app.asar` в папке `resources`, плагин меняет `resources/app/index.js`. При удалении оба возвращают всё как было.
- Модификация клиента нарушает правила Discord. Используй на свой риск.
- Проект не связан с Discord и NVIDIA.
