// Runs in Discord's main process. Puts the frame generator into Discord's page and keeps status.json
// up to date for the DiscordRTXVSR program.
"use strict";
const fs = require("fs"), path = require("path"), { app } = require("electron");
const HOSTS = /^https:\/\/((ptb|canary)\.)?discord\.com\//;
const read = (name, encoding) => fs.readFileSync(path.join(__dirname, ...name.split("/")), encoding);

function pageScript() {
    // The engine is an ES module. Without its exports it can be joined with the worker into one script.
    const glue = read("engine/flyhigh_web.js", "utf8")
        .replace(/^export (class|function)/gm, "$1")
        .replace(/^export \{[^}]*\};?/gm, "")
        .replace(/import\.meta\.url/g, '""');
    const payload = {
        worker: glue + "\n" + read("worker.js", "utf8"),
        wasm: read("engine/flyhigh_web_bg.wasm", "base64"),
        weights: read("engine/flyhighfg.bin", "base64"),
        manifest: read("engine/flyhighfg.json", "utf8"),
        graph: read("engine/graph.json", "utf8")
    };
    return `(${read("hook.js", "utf8").trim().replace(/;$/, "")})(${JSON.stringify(payload)});0`;
}

const PREFIX = "[RTX FG] ";
function saveStatus(text) {
    try { fs.writeFileSync(path.join(__dirname, "status.json"), JSON.stringify({ pid: process.pid, time: Date.now(), ...JSON.parse(text) })); }
    catch (e) { console.error("[RTX FG]", e); }
}

app.on("web-contents-created", (_, contents) => {
    contents.on("dom-ready", () => {
        if (!HOSTS.test(contents.getURL())) return;
        try { contents.executeJavaScript(pageScript()).catch(e => console.error("[RTX FG]", e)); }
        catch (e) { console.error("[RTX FG]", e); }
    });
    contents.on("console-message", (event, _level, message) => {
        const text = event.message ?? message;
        if (typeof text === "string" && text.startsWith(PREFIX) && HOSTS.test(contents.getURL())) saveStatus(text.slice(PREFIX.length));
    });
});
