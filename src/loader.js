/*DiscordRTXVSR-loader*/
const path = require("path"), fs = require("original-fs"), { app } = require("electron");
const BACKUP = "rtxvsr.app.asar";

function patchNewVersion() {
    try {
        const own = path.join(process.resourcesPath, "app.asar");
        if (path.resolve(__dirname) !== path.resolve(own)) return;
        const current = path.dirname(process.execPath), root = path.dirname(current);
        const latest = fs.readdirSync(root).filter(n => /^app-\d/.test(n))
            .sort((a, b) => a.localeCompare(b, undefined, { numeric: true })).pop();
        if (!latest || latest === path.basename(current)) return;
        const dir = path.join(root, latest, "resources");
        const target = path.join(dir, "app.asar"), backup = path.join(dir, BACKUP);
        if (!fs.existsSync(target) || fs.existsSync(backup) || fs.statSync(target).size < 10000) return;
        fs.renameSync(target, backup);
        try { fs.copyFileSync(own, target); }
        catch (e) { fs.rmSync(target, { force: true }); fs.renameSync(backup, target); throw e; }
    } catch (e) { console.error("[RTX VSR]", e); }
}
app.on("before-quit", patchNewVersion);
const Emitter = require("events").prototype, emit = Emitter.emit;
Emitter.emit = function (name) {
    if (name === "host-updated") patchNewVersion();
    return emit.apply(this, arguments);
};

const original = path.join(__dirname, "..", BACKUP);
const pkg = require(path.join(original, "package.json"));
app.setAppPath(original);
require.main.filename = path.join(original, pkg.main);
require(require.main.filename);
