// Runs in Discord's main process. Puts frame generation and upscaling into Discord's page and keeps status.json
// up to date for the DiscordRTXVSR program.
"use strict";
const fs = require("fs"), path = require("path"), { app } = require("electron");
const HOSTS = /^https:\/\/((ptb|canary)\.)?discord\.com\//;
const read = (name, encoding) => fs.readFileSync(path.join(__dirname, ...name.split("/")), encoding);

function pageScript(options) {
    // The engine is an ES module. Without its exports it can be joined with the worker into one script.
    const glue = read("engine/flyhigh_web.js", "utf8")
        .replace(/^export (class|function)/gm, "$1")
        .replace(/^export \{[^}]*\};?/gm, "")
        .replace(/import\.meta\.url/g, '""');
    const payload = { options, worker: [glue, options.upscale ? read("upscale/websr.js", "utf8") : "", read("worker.js", "utf8")].join("\n") };
    if (options.framegen) Object.assign(payload, {
        wasm: read("engine/flyhigh_web_bg.wasm", "base64"),
        weights: read("engine/flyhighfg.bin", "base64"),
        manifest: read("engine/flyhighfg.json", "utf8"),
        graph: read("engine/graph.json", "utf8")
    });
    if (options.upscale) payload.networks = ["l", "m", "s"].map(size => [size, JSON.parse(read(`upscale/cnn-2x-${size}-${options.upscale}.json`, "utf8"))]);
    return `(${read("hook.js", "utf8").trim().replace(/;$/, "")})(${JSON.stringify(payload)});0`;
}

const PREFIX = "[RTX FG] ";
function saveStatus(text, options) {
    try { fs.writeFileSync(path.join(__dirname, "status.json"), JSON.stringify({ pid: process.pid, time: Date.now(), options, ...JSON.parse(text) })); }
    catch (e) { console.error("[RTX FG]", e); }
}

let started = false;
function start(options) {
    if (started) return;
    started = true;
    // What the network was trained on: 3d (games), rl (live action) or an (anime).
    if (options.upscale && !["3d", "rl", "an"].includes(options.upscale)) options = { ...options, upscale: "3d" };
    app.on("web-contents-created", (_, contents) => attach(contents, options));
}
module.exports = start;
// Version 1.3 only loaded this file and meant frame generation.
process.nextTick(() => start({ framegen: true }));

function attach(contents, options) {
    contents.on("dom-ready", () => {
        if (!HOSTS.test(contents.getURL())) return;
        try { contents.executeJavaScript(pageScript(options)).catch(e => console.error("[RTX FG]", e)); }
        catch (e) { console.error("[RTX FG]", e); }
    });
    contents.on("console-message", (event, _level, message) => {
        const text = event.message ?? message;
        if (typeof text === "string" && text.startsWith(PREFIX) && HOSTS.test(contents.getURL())) saveStatus(text.slice(PREFIX.length), options);
    });

}
