using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

namespace DiscordRtxVsr
{
    /// <summary>The files Discord loads for frame generation and upscaling, and what they report back.</summary>
    static class Framegen
    {
        const string Prefix = "framegen/";

        public class Status
        {
            public int pid;
            public string error;
            public bool live;           // takes new settings without a restart
            public Options options = new Options { framegen = true };
            public List<Stream> streams = new List<Stream>();
        }
        public class Options { public bool framegen; public string upscale; }
        public class Stream { public int @in; public int @out; public int height; public double ms; public bool slow; public string upscale; }

        static string Dir(string baseDir) { return Path.Combine(baseDir, "DiscordRTXVSR", "framegen"); }
        public static string MainFile(string baseDir) { return Path.Combine(Dir(baseDir), "main.js"); }

        public static Options ReadConfig(string moduleFile)
        {
            try
            {
                var file = Path.Combine(Path.GetDirectoryName(moduleFile), "config.json");
                return File.Exists(file) ? new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(file)) : null;
            }
            catch (Exception e) { Trace.WriteLine(e); return null; }
        }

        /// <summary>A running Discord notices this within a second.</summary>
        public static void WriteConfig(string baseDir, Features on)
        {
            Directory.CreateDirectory(Dir(baseDir));
            File.WriteAllText(Path.Combine(Dir(baseDir), "config.json"),
                new JavaScriptSerializer().Serialize(new Options { framegen = on.Framegen, upscale = on.Upscale ?? "" }));
        }

        static IEnumerable<string> Files
        {
            get { return Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.StartsWith(Prefix)); }
        }

        public static void Write(string baseDir)
        {
            foreach (var name in Files)
            {
                var file = Path.Combine(Dir(baseDir), name.Substring(Prefix.Length).Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                using (var target = File.Create(file)) source.CopyTo(target);
            }
        }

        public static void Delete(string baseDir)
        {
            var dir = Dir(baseDir);
            if (!Directory.Exists(dir)) return;
            foreach (var name in Files) File.Delete(Path.Combine(dir, name.Substring(Prefix.Length).Replace('/', '\\')));
            File.Delete(Path.Combine(dir, "status.json"));
            File.Delete(Path.Combine(dir, "config.json"));
            // Only empty folders are removed.
            foreach (var d in new[] { Path.Combine(dir, "engine"), Path.Combine(dir, "upscale"), dir, Path.GetDirectoryName(dir) })
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        }

        /// <summary>The last report, or null if it does not come from one of the given processes.</summary>
        public static Status Read(string baseDir, ICollection<int> running)
        {
            try
            {
                var file = Path.Combine(Dir(baseDir), "status.json");
                if (!File.Exists(file)) return null;
                var status = new JavaScriptSerializer().Deserialize<Status>(File.ReadAllText(file));
                return status != null && running.Contains(status.pid) ? status : null;
            }
            catch (Exception e) { Trace.WriteLine(e); return null; }
        }
    }
}
