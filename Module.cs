using System;
using System.Collections.Generic;
using System.IO;

namespace Sentinel
{
    /// <summary>
    /// One module: an exe in modules\ or modules\&lt;Name&gt;\, plus an optional sentinel.ini next to it:
    ///   install=&lt;args&gt;    run once by "Sentinel install"          (default: --quiet)
    ///   uninstall=&lt;args&gt;  run once by "Sentinel uninstall"        (default: --uninstall --quiet)
    ///   host=&lt;args&gt;       run as a child of the Sentinel service, restarted if it exits (default: none)
    /// A hosted module must stop when the manual-reset event Global\Sentinel.Stop is set.
    /// </summary>
    internal sealed class Module
    {
        public string Name;
        public string Exe;
        public string InstallArgs = "--quiet";
        public string UninstallArgs = "--uninstall --quiet";
        public string HostArgs; // null: the module is not hosted

        /// <summary>Name of the module's service inside the shared Sentinel process, e.g. SentinelNanoAV.</summary>
        public string ServiceName { get { return ServiceNameFor(Name); } }

        public static string ServiceNameFor(string moduleName)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder("Sentinel");
            foreach (char c in moduleName) if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        public static List<Module> Find(string modulesDir)
        {
            List<Module> list = new List<Module>();
            if (!Directory.Exists(modulesDir)) return list;
            List<string> exes = new List<string>(Directory.GetFiles(modulesDir, "*.exe", SearchOption.TopDirectoryOnly));
            foreach (string dir in Directory.GetDirectories(modulesDir))
                exes.AddRange(Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly));
            exes.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string exe in exes) list.Add(Load(exe));
            return list;
        }

        private static Module Load(string exe)
        {
            Module m = new Module();
            m.Exe = exe;
            m.Name = Path.GetFileNameWithoutExtension(exe);
            string ini = Path.Combine(Path.GetDirectoryName(exe), "sentinel.ini");
            if (!File.Exists(ini)) return m;
            foreach (string raw in File.ReadAllLines(ini))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                if (key == "install") m.InstallArgs = value;
                else if (key == "uninstall") m.UninstallArgs = value;
                else if (key == "host") m.HostArgs = value.Length == 0 ? null : value;
            }
            return m;
        }
    }
}
