using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DiscordRtxVsr
{
    /// <summary>One installed Discord channel: Stable, PTB or Canary.</summary>
    class DiscordInstall
    {
        public string Root;
        public string Name;
        public string AppDir;      // newest classic (Electron) version, null if there is none
        public bool HasPhoenix;

        public static List<DiscordInstall> FindAll(string baseDir)
        {
            var result = new List<DiscordInstall>();
            foreach (var name in new[] { "Discord", "DiscordPTB", "DiscordCanary" })
            {
                var root = Path.Combine(baseDir, name);
                if (!Directory.Exists(root)) continue;
                var install = new DiscordInstall
                {
                    Root = root,
                    Name = name,
                    AppDir = Directory.GetDirectories(root, "app-*")
                        .Where(d => Regex.IsMatch(Path.GetFileName(d), @"^app-\d+(\.\d+){1,3}$"))
                        .Where(d => Directory.Exists(Path.Combine(d, "resources")))
                        .OrderBy(d => new Version(Path.GetFileName(d).Substring(4))).LastOrDefault(),
                    HasPhoenix = Directory.GetDirectories(root, "phoenix-*").Length > 0
                };
                if (install.AppDir != null || install.HasPhoenix) result.Add(install);
            }
            return result;
        }
    }

    struct Features
    {
        public bool Vsr, Framegen;
        public bool Patched;            // the module is loaded when Discord starts
        public string Upscale;          // the kind of network: 3d, rl or an. Null is off
        public bool Module { get { return Framegen || Upscale != null; } }
        public bool Any { get { return Vsr || Module; } }
    }

    /// <summary>
    /// Discord ships its engine with the NvidiaVpSuperResolution feature off. It can only be turned on
    /// while Discord starts, so a line (src/patch.js) is added in front of Discord's startup code.
    /// </summary>
    static class Patcher
    {
        const string Mark = "/*DiscordRTXVSR*/";
        const string LoaderMark = "/*DiscordRTXVSR-loader*/";
        const string Backup = "rtxvsr.app.asar";
        const int SmallAsar = 10000;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        const string ModuleMark = "/*module*/", OldFramegenMark = "/*framegen*/";

        /// <summary>What Discord starts with. Frame generation and the AI upscaler are switched in config.json.</summary>
        public static Features Read(string appDir, string moduleFile)
        {
            var res = Path.Combine(appDir, "resources");
            var file = FindLoader(res) ?? BetterDiscordIndex(res) ?? Path.Combine(res, "app.asar");
            var code = IsSmall(file) ? ReadShared(file) : "";
            var old = code.Contains(OldFramegenMark) || code.Contains("\"upscale\":");
            var on = new Features { Vsr = code.Contains("NvidiaVpSuperResolution"), Patched = old || code.Contains(ModuleMark) };
            if (!on.Patched) return on;
            var config = Framegen.ReadConfig(moduleFile);
            if (config != null)
            {
                on.Framegen = config.framegen;
                on.Upscale = string.IsNullOrEmpty(config.upscale) ? null : config.upscale;
            }
            else if (old)
            {
                // The first test versions kept the settings in the patch itself.
                var upscale = Regex.Match(code, "\"upscale\":\"(\\w+)\"");
                on.Framegen = code.Contains(OldFramegenMark);
                on.Upscale = upscale.Success ? upscale.Groups[1].Value : null;
            }
            return on;
        }

        static string Patch(Features on, string moduleFile)
        {
            return Mark + (on.Vsr ? Resource("patch.js").Replace(Mark, "").Trim() + ";" : "") + ModuleMark +
                "try{require(" + new JavaScriptSerializer().Serialize(moduleFile) + ")()}catch(e){console.error(\"[RTX FG]\",e)}" + Mark + "\n";
        }

        /// <summary>BetterDiscord starts from a plain file, everything else is locked while Discord runs.</summary>
        public static bool NeedsDiscordClosed(string appDir)
        {
            var res = Path.Combine(appDir, "resources");
            return FindLoader(res) != null || BetterDiscordIndex(res) == null;
        }

        public static void Apply(string appDir, Features on, string moduleFile)
        {
            if (on.Any) Install(appDir, Patch(on, moduleFile)); else Uninstall(appDir);
        }

        static void Install(string appDir, string patch)
        {
            var res = Path.Combine(appDir, "resources");
            var loader = FindLoader(res);
            if (loader != null)
            {
                EditSmallAsar(loader, code => patch + RemovePatch(code));
                return;
            }

            var bd = BetterDiscordIndex(res);
            if (bd != null)
            {
                File.WriteAllText(bd, patch + RemovePatch(File.ReadAllText(bd)), Utf8);
                return;
            }

            var asar = Path.Combine(res, "app.asar");
            if (!File.Exists(asar)) throw new FileNotFoundException("app.asar not found in " + res);
            if (IsSmall(asar))
            {
                EditSmallAsar(asar, code => patch + RemovePatch(code));
                return;
            }

            // No other mod: keep the original next to it and start through our loader.
            var backup = Path.Combine(res, Backup);
            var name = PackageName(asar);
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(asar, backup);
            try
            {
                WriteAsar(asar, new Dictionary<string, string>
                {
                    { "index.js", patch + Resource("loader.js") },
                    { "package.json", new JavaScriptSerializer().Serialize(new { name = name, main = "index.js" }) }
                });
            }
            catch
            {
                if (File.Exists(asar)) File.Delete(asar);
                File.Move(backup, asar);
                throw;
            }
        }

        static void Uninstall(string appDir)
        {
            var res = Path.Combine(appDir, "resources");
            var loader = FindLoader(res);
            if (loader != null)
            {
                var backup = Path.Combine(res, Backup);
                if (!File.Exists(backup)) throw new FileNotFoundException(Backup + " not found in " + res);
                var old = loader + ".rtxvsr-old";
                File.Move(loader, old);
                try { File.Move(backup, loader); }
                catch { File.Move(old, loader); throw; }
                File.Delete(old);
                return;
            }
            var bd = BetterDiscordIndex(res);
            if (bd != null)
            {
                File.WriteAllText(bd, RemovePatch(File.ReadAllText(bd)), Utf8);
                return;
            }
            var asar = Path.Combine(res, "app.asar");
            if (IsSmall(asar) && ReadShared(asar).Contains(Mark)) EditSmallAsar(asar, RemovePatch);
        }

        static string BetterDiscordIndex(string res)
        {
            var index = Path.Combine(res, "app", "index.js");
            return File.Exists(index) && File.Exists(Path.Combine(res, "betterdiscord.app.asar")) ? index : null;
        }

        static string FindLoader(string res)
        {
            // A mod installed after ours may have renamed our loader.
            return new[] { "app.asar", "_app.asar", "betterdiscord.app.asar" }
                .Select(n => Path.Combine(res, n))
                .FirstOrDefault(p => IsSmall(p) && ReadShared(p).Contains(LoaderMark));
        }

        static bool IsSmall(string file) { return File.Exists(file) && new FileInfo(file).Length < SmallAsar; }

        static byte[] ReadBytes(string file)
        {
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        static string ReadShared(string file) { return Utf8.GetString(ReadBytes(file)); }

        static string RemovePatch(string code)
        {
            var end = code.LastIndexOf(Mark, StringComparison.Ordinal);
            if (end < 0) return code;
            code = code.Substring(end + Mark.Length);
            return code.StartsWith("\n") ? code.Substring(1) : code;
        }

        static Dictionary<string, object> Header(byte[] head, int jsonSize)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 };
            var root = (Dictionary<string, object>)json.DeserializeObject(Utf8.GetString(head, 0, jsonSize));
            return (Dictionary<string, object>)root["files"];
        }

        static void EditSmallAsar(string file, Func<string, string> edit)
        {
            var bytes = ReadBytes(file);
            var start = 8 + BitConverter.ToInt32(bytes, 4);
            var size = BitConverter.ToInt32(bytes, 12);
            var files = new Dictionary<string, string>();
            foreach (var pair in Header(bytes.Skip(16).Take(size).ToArray(), size))
            {
                var info = (Dictionary<string, object>)pair.Value;
                if (!info.ContainsKey("offset")) throw new InvalidDataException("Unknown app.asar, nothing was changed");
                files[pair.Key] = Utf8.GetString(bytes, start + int.Parse((string)info["offset"]), (int)info["size"]);
            }
            if (!files.ContainsKey("index.js")) throw new InvalidDataException("Unknown app.asar, nothing was changed");
            files["index.js"] = edit(files["index.js"]);
            WriteAsar(file, files);
        }

        static string PackageName(string file)
        {
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                r.ReadInt32();
                var start = 8 + r.ReadInt32();
                r.ReadInt32();
                var size = r.ReadInt32();
                var info = (Dictionary<string, object>)Header(r.ReadBytes(size), size)["package.json"];
                r.BaseStream.Position = start + long.Parse((string)info["offset"]);
                var package = Utf8.GetString(r.ReadBytes((int)info["size"]));
                return (string)((Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(package))["name"];
            }
        }

        static void WriteAsar(string file, Dictionary<string, string> files)
        {
            var entries = new Dictionary<string, object>();
            var body = new MemoryStream();
            foreach (var pair in files)
            {
                var data = Utf8.GetBytes(pair.Value);
                entries[pair.Key] = new Dictionary<string, object> { { "size", data.Length }, { "offset", body.Length.ToString() } };
                body.Write(data, 0, data.Length);
            }
            var json = Utf8.GetBytes(new JavaScriptSerializer().Serialize(new { files = entries }));
            var padded = (json.Length + 3) / 4 * 4;
            var temp = file + ".rtxvsr-tmp";
            try
            {
                using (var w = new BinaryWriter(File.Create(temp)))
                {
                    foreach (var n in new[] { 4, padded + 8, padded + 4, json.Length }) w.Write(n);
                    w.Write(json);
                    w.Write(new byte[padded - json.Length]);
                    w.Write(body.ToArray());
                }
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
            }
            finally { File.Delete(temp); }
        }

        static string Resource(string name)
        {
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name), Utf8))
                return r.ReadToEnd().Replace("\r\n", "\n");
        }
    }
}
