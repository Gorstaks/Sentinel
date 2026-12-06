using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("Sentinel")]
[assembly: AssemblyProduct("Sentinel")]
[assembly: AssemblyDescription("Runs NanoAV, ScriptKiddieShield, PasswordRotator and future modules under one service")]
[assembly: AssemblyVersion("0.0.1.0")]
[assembly: AssemblyFileVersion("0.0.1.0")]

namespace Sentinel
{
    /// <summary>
    /// install (default): copy Sentinel and modules\ to %ProgramFiles%\Sentinel, run each module's install,
    ///                    then install and start the Sentinel service, which runs the hosted modules as children.
    /// uninstall:         stop and delete the service, run each module's uninstall, remove the program folder.
    /// </summary>
    internal static class Program
    {
        private const string Title = "Sentinel";
        private const int ModuleTimeoutMs = 120000;

        [STAThread]
        private static int Main(string[] args)
        {
            bool quiet = false;
            string cmd = "install";
            foreach (string a in args)
            {
                string s = a.Trim('-', '/').ToLowerInvariant();
                if (s == "quiet") { quiet = true; continue; }
                cmd = s;
            }

            if (cmd == "service")
            {
                ModuleService.RunAll();
                return 0;
            }

            if (cmd != "install" && cmd != "uninstall" && cmd != "list" && cmd != "log")
            {
                Say(quiet,
                    "Sentinel\n\n" +
                    "(no arguments)   install Sentinel and every module, start the Sentinel service\n" +
                    "uninstall        remove the Sentinel service and every module\n" +
                    "list             show the modules found\n" +
                    "log              open the log\n" +
                    "--quiet          no message boxes; result is the exit code\n\n" +
                    "Exit code: 0 all ok, 1 a module failed, 2 unknown switch, 4 no modules, 5 UAC declined.",
                    MessageBoxIcon.Information);
                return 2;
            }

            try
            {
                if (cmd == "log") { OpenLog(); return 0; }

                if (cmd == "list")
                {
                    List<string> names = EmbeddedModuleNames();
                    Say(quiet, names.Count == 0 ? "No modules are embedded in this Sentinel.exe." : "Embedded modules:\n\n" + string.Join("\n", names.ToArray()),
                        MessageBoxIcon.Information);
                    return 0;
                }

                // Modules install services, policies and accounts settings: administrator, one UAC prompt for all.
                if (!IsAdmin()) return Elevate(args);

                return cmd == "install" ? Install(quiet) : Uninstall(quiet);
            }
            catch (Exception ex)
            {
                Log("Fatal: " + ex);
                Say(quiet, "Error: " + ex.Message + "\n\nSee " + LogFile, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int Install(bool quiet)
        {
            if (EmbeddedModuleNames().Count == 0)
            {
                Log("No modules are embedded in " + Assembly.GetExecutingAssembly().Location);
                Say(quiet, "No modules are embedded in this Sentinel.exe. Build it with build.bat.", MessageBoxIcon.Warning);
                return 4;
            }

            // Stop the running services (and with them the modules) so their files can be replaced.
            RemoveServices(false);
            KillModuleProcesses(ModulesDir);
            InstallFiles();

            StringBuilder report = new StringBuilder();
            List<Module> modules = Module.Find(ModulesDir);
            int failed = RunAll(modules, true, report);

            // One service per hosted module, all sharing the Sentinel.exe process.
            string exe = Path.Combine(InstallDir, "Sentinel.exe");
            string binPath = "\"" + exe + "\" service";
            List<Module> hosted = modules.FindAll(delegate (Module m) { return m.HostArgs != null; });
            foreach (Module m in hosted)
                ServiceInstaller.Install(m.ServiceName, "Sentinel: " + m.Name, m.Name + ", run by Sentinel.", binPath);
            foreach (Module m in hosted)
            {
                try { ServiceInstaller.Start(m.ServiceName); }
                catch (Exception ex)
                {
                    failed++;
                    Log("Could not start " + m.ServiceName + ": " + ex.Message);
                    report.AppendLine("FAILED  " + m.Name + " (service did not start)");
                }
            }
            Log("Services installed and started in " + exe + ": " + hosted.Count);

            Say(quiet, "Sentinel is installed and running.\n\n" + report + "\nLog: " + LogFile,
                failed == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return failed == 0 ? 0 : 1;
        }

        private static int Uninstall(bool quiet)
        {
            RemoveServices(true);
            KillModuleProcesses(ModulesDir);
            Log("Services removed");

            // Uninstall with the installed modules; if they are gone, unpack the embedded ones to run their uninstall.
            List<Module> modules = Module.Find(ModulesDir);
            if (modules.Count == 0)
            {
                ExtractModules(ModulesDir);
                modules = Module.Find(ModulesDir);
            }
            StringBuilder report = new StringBuilder();
            int failed = RunAll(modules, false, report);

            RemoveFiles();
            Say(quiet, "Sentinel: uninstall finished.\n\n" + report + "\nLog: " + LogFile,
                failed == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return failed == 0 ? 0 : 1;
        }

        /// <summary>
        /// Stops every Sentinel module service (installed or embedded modules) and the single "Sentinel" service of
        /// 0.0.1 builds. The old single service is always deleted; module services only when <paramref name="delete"/>.
        /// </summary>
        private static void RemoveServices(bool delete)
        {
            List<string> names = new List<string>();
            foreach (Module m in Module.Find(ModulesDir)) names.Add(m.ServiceName);
            foreach (string n in EmbeddedModuleNames())
            {
                string s = Module.ServiceNameFor(n);
                if (!names.Contains(s)) names.Add(s);
            }
            foreach (string s in names)
            {
                if (delete) ServiceInstaller.Delete(s);
                else ServiceInstaller.Stop(s);
            }
            ServiceInstaller.Delete("Sentinel");
        }

        private static int RunAll(List<Module> modules, bool install, StringBuilder report)
        {
            int failed = 0;
            foreach (Module m in modules)
            {
                string arguments = install ? m.InstallArgs : m.UninstallArgs;
                int rc = Run(m.Exe, arguments);
                if (rc != 0) failed++;
                Log(m.Name + " " + arguments + " -> exit " + rc);
                report.AppendLine((rc == 0 ? "OK      " : "FAILED  ") + m.Name + (rc == 0 ? "" : " (exit " + rc + ")"));
            }
            return failed;
        }

        // ------------------------------------------------------------------ paths

        private static string BaseDir
        {
            get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
        }

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sentinel"); }
        }

        /// <summary>The installed modules, which the service runs.</summary>
        public static string ModulesDir
        {
            get { return Path.Combine(InstallDir, "modules"); }
        }

        private static string LogDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Sentinel"); }
        }

        private static string LogFile
        {
            get { return Path.Combine(LogDir, "sentinel.log"); }
        }

        private static bool RunningFromInstallDir
        {
            get { return string.Equals(Path.GetFullPath(BaseDir).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        }

        // ------------------------------------------------------------------ files

        /// <summary>
        /// Copies Sentinel.exe to %ProgramFiles%\Sentinel and unpacks the embedded modules into its modules\ folder,
        /// replacing the old one.
        /// </summary>
        private static void InstallFiles()
        {
            Directory.CreateDirectory(InstallDir);
            if (!RunningFromInstallDir)
            {
                string exe = Path.Combine(InstallDir, "Sentinel.exe");
                ClearReadOnly(exe);
                File.Copy(Assembly.GetExecutingAssembly().Location, exe, true);
                ClearReadOnly(exe);
            }
            ExtractModules(ModulesDir);
            Log("Installed Sentinel and its modules to " + InstallDir);
        }

        // build.bat embeds every file of modules\ as a resource named "modules/<Name>/<file>" (or "modules/<file>").
        private const string ResourcePrefix = "modules/";

        private static List<string> EmbeddedModuleNames()
        {
            List<string> names = new List<string>();
            foreach (string r in Assembly.GetExecutingAssembly().GetManifestResourceNames())
            {
                if (!r.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (!r.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                names.Add(Path.GetFileNameWithoutExtension(r.Substring(r.LastIndexOf('/') + 1)));
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>Writes the embedded modules to <paramref name="target"/>, after deleting what is there.</summary>
        private static void ExtractModules(string target)
        {
            if (Directory.Exists(target)) DeleteTree(target);
            Directory.CreateDirectory(target);
            Assembly self = Assembly.GetExecutingAssembly();
            foreach (string r in self.GetManifestResourceNames())
            {
                if (!r.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string relative = r.Substring(ResourcePrefix.Length);
                if (relative.Length == 0 || relative.Contains("..") || relative.Contains(":")) continue;
                string dest = Path.Combine(target, relative.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using (Stream src = self.GetManifestResourceStream(r))
                using (FileStream dst = new FileStream(dest, FileMode.Create, FileAccess.Write))
                    src.CopyTo(dst);
            }
        }

        /// <summary>Removes %ProgramFiles%\Sentinel. A running Sentinel.exe there cannot delete itself, so it is left.</summary>
        private static void RemoveFiles()
        {
            if (!Directory.Exists(InstallDir)) return;
            try
            {
                if (Directory.Exists(ModulesDir)) DeleteTree(ModulesDir);
                if (!RunningFromInstallDir) DeleteTree(InstallDir);
                Log("Removed " + InstallDir + (RunningFromInstallDir ? " (except the running Sentinel.exe)" : ""));
            }
            catch (Exception ex) { Log("Could not remove " + InstallDir + ": " + ex.Message); }
        }

        private static void DeleteTree(string dir)
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) ClearReadOnly(f);
            Directory.Delete(dir, true);
        }

        private static void ClearReadOnly(string file)
        {
            if (File.Exists(file)) File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }

        // ------------------------------------------------------------------ processes

        /// <summary>Kills every process whose image is under <paramref name="dir"/>.</summary>
        public static void KillModuleProcesses(string dir)
        {
            string prefix = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string image = p.MainModule.FileName;
                    if (image.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(5000);
                        Log("Killed leftover module process " + image + " (pid " + p.Id + ")");
                    }
                }
                catch { } // system and protected processes cannot be inspected; they are not ours
                finally { p.Dispose(); }
            }
        }

        /// <summary>Runs one module command without a window. Returns its exit code, or -1 on start failure or timeout.</summary>
        private static int Run(string exe, string arguments)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, arguments);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(ModuleTimeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        Log(Path.GetFileName(exe) + " timed out after " + (ModuleTimeoutMs / 1000) + " s and was stopped");
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Log(Path.GetFileName(exe) + " did not start: " + ex.Message);
                return -1;
            }
        }

        // ------------------------------------------------------------------ misc

        private static readonly object LogLock = new object();

        public static void Log(string line)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(LogDir);
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
                }
            }
            catch { }
        }

        private static void OpenLog()
        {
            if (!File.Exists(LogFile)) { MessageBox.Show("No log yet.", Title); return; }
            Process.Start(new ProcessStartInfo(LogFile) { UseShellExecute = true });
        }

        private static void Say(bool quiet, string text, MessageBoxIcon icon)
        {
            if (!quiet) MessageBox.Show(text, Title, MessageBoxButtons.OK, icon);
        }

        private static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>Relaunch elevated: this is the single UAC prompt.</summary>
        private static int Elevate(string[] args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location);
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            StringBuilder sb = new StringBuilder();
            foreach (string a in args) sb.Append('"').Append(a).Append("\" ");
            psi.Arguments = sb.ToString();
            try { Process.Start(psi); return 0; }
            catch { return 5; } // UAC declined
        }
    }
}
