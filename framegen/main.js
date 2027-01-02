// Runs in Discord's main process. Puts frame generation and upscaling into Discord's page and keeps status.json
// up to date for the DiscordRTXVSR program.
"use strict";
const fs = require("fs"), path = require("path"), { app } = require("electron");
const HOSTS = /^https:\/\/((ptb|canary)\.)?discord\.com\//;
const read = (name, encoding) => fs.readFileSync(path.join(__dirname, ...name.split("/")), encoding);

// Everything the page needs for what is switched on.
function pagePayload(options) {
    if (!options.framegen && !options.upscale) return { options };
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
    return payload;
}
const pageScript = options => `(${read("hook.js", "utf8").trim().replace(/;$/, "")})(${JSON.stringify(pagePayload(options))});0`;

const PREFIX = "[RTX FG] ";
let options = {};
const pages = new Set();

// live tells the program that this Discord takes changes without a restart.
function saveStatus(text) {
    try {
        fs.writeFileSync(path.join(__dirname, "status.json"),
            JSON.stringify({ pid: process.pid, time: Date.now(), live: true, options, ...JSON.parse(text) }));
    } catch (e) { console.error("[RTX FG]", e); }
}

// The program writes config.json. The first test versions passed the options when loading this file.
const CONFIG = path.join(__dirname, "config.json");
function readConfig() {
    try {
        const { framegen, upscale } = JSON.parse(fs.readFileSync(CONFIG, "utf8"));
        // What the network was trained on: 3d (games), rl (live action) or an (anime).
        return { framegen: framegen === true, upscale: ["3d", "rl", "an"].includes(upscale) ? upscale : "" };
    } catch { return null; }
}

let started = false;
function start(given) {
    if (started) return;
    started = true;
    options = readConfig() ?? { framegen: !!given?.framegen, upscale: given?.upscale || "" };
    app.on("web-contents-created", (_, contents) => attach(contents));
    fs.watchFile(CONFIG, { interval: 400 }, () => {
        const next = readConfig();
        if (!next || JSON.stringify(next) === JSON.stringify(options)) return;
        options = next;
        saveStatus('{"streams":[]}');
        for (const contents of pages) {
            if (contents.isDestroyed()) { pages.delete(contents); continue; }
            run(contents, `window.__rtxFramegen?.set(${JSON.stringify(pagePayload(options))});0`);
        }
    });
}
module.exports = start;
// An early test version only loaded this file and meant frame generation.
process.nextTick(() => start({ framegen: true }));

function run(contents, script) {
    contents.executeJavaScript(script).catch(e => console.error("[RTX FG]", e));
}

function attach(contents) {
    contents.on("dom-ready", () => {
        pages.delete(contents);
        if (!HOSTS.test(contents.getURL())) return;
        pages.add(contents);
        try { run(contents, pageScript(options)); } catch (e) { console.error("[RTX FG]", e); }
    });
    contents.on("console-message", (event, _level, message) => {
        const text = event.message ?? message;
        if (typeof text === "string" && text.startsWith(PREFIX) && HOSTS.test(contents.getURL())) saveStatus(text.slice(PREFIX.length));
    });
}
