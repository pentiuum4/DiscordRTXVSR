/**
 * @name DiscordRTXVSR
 * @author pentiuum4
 * @authorLink https://github.com/pentiuum4
 * @version 1.2.0
 * @description Enables NVIDIA RTX Video Super Resolution for streams and videos in Discord. Requires an RTX GPU, Windows and one Discord restart. | Включает RTX Video Super Resolution в Discord.
 * @website https://github.com/pentiuum4/DiscordRTXVSR
 * @source https://github.com/pentiuum4/DiscordRTXVSR/blob/main/DiscordRTXVSR.plugin.js
 */

// Discord ships its engine with the NvidiaVpSuperResolution feature turned off, and it can only be
// turned on while Discord starts. This plugin adds that to resources/app/index.js, the small file
// BetterDiscord starts from, and removes it again when the plugin is disabled.

const fs = require("fs");
const path = require("path");

const MARK = "/*DiscordRTXVSR*/";
// Keep this line identical to src/patch.js, build.ps1 checks it.
const PATCH = MARK + 'try{const c=require("electron").app.commandLine,k="enable-features",f="NvidiaVpSuperResolution",set=c.appendSwitch.bind(c),add=v=>[...new Set([...(v||"").split(","),f])].filter(Boolean).join(",");c.appendSwitch=(s,v)=>s===k?set(s,add(v)):v===undefined?set(s):set(s,v);set(k,add(c.getSwitchValue(k)));process.env.DISCORD_RTX_VSR=String(process.pid)}catch(e){console.error("[RTX VSR]",e)}' + MARK + "\n";

module.exports = class DiscordRTXVSR {
    start() {
        try {
            const file = this.findFile();
            if (!file) {
                BdApi.UI.alert("DiscordRTXVSR", "This BetterDiscord installation is not supported. Update BetterDiscord, or use the DiscordRTXVSR program instead of the plugin.");
                return;
            }
            const code = fs.readFileSync(file, "utf8");
            const patched = PATCH + this.removePatch(code);
            if (patched !== code) fs.writeFileSync(file, patched);
            if (!this.isActive()) this.askRestart("RTX Video Super Resolution will turn on after Discord restarts.");
        } catch (error) {
            this.fail(error);
        }
    }

    stop() {
        try {
            const file = this.findFile();
            if (!file) return;
            const code = fs.readFileSync(file, "utf8");
            const original = this.removePatch(code);
            if (original === code) return;
            fs.writeFileSync(file, original);
            BdApi.UI.showToast("RTX Video Super Resolution will turn off after Discord restarts.", { type: "info" });
        } catch (error) {
            this.fail(error);
        }
    }

    findFile() {
        if (process.platform !== "win32") return null;
        const resources = process.resourcesPath ?? path.join(path.dirname(process.execPath), "resources");
        const file = path.join(resources, "app", "index.js");
        return fs.existsSync(file) && fs.readFileSync(file, "utf8").includes("betterdiscord.app.asar") ? file : null;
    }

    removePatch(code) {
        const end = code.lastIndexOf(MARK);
        return end < 0 ? code : code.slice(end + MARK.length).replace(/^\n/, "");
    }

    // The patch stores the id of the Discord process it ran in. A restarted Discord can inherit an old value.
    isActive() {
        const pid = process.env.DISCORD_RTX_VSR;
        return Boolean(pid) && (!process.ppid || pid === String(process.ppid));
    }

    askRestart(text) {
        BdApi.UI.showConfirmationModal("DiscordRTXVSR", text, {
            confirmText: "Restart now",
            cancelText: "Later",
            onConfirm: () => require("electron").ipcRenderer.send("bd-relaunch-app")
        });
    }

    fail(error) {
        console.error("[DiscordRTXVSR]", error);
        BdApi.UI.showToast(`DiscordRTXVSR: ${error.message}`, { type: "error" });
    }
};
