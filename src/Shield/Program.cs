using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;

namespace ScriptKiddieShield
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0].Trim('-', '/').ToLowerInvariant() : "install";
            bool audit = Array.Exists(args, delegate (string a) { return a.Trim('-', '/').ToLowerInvariant() == "audit"; });

            try
            {
                switch (cmd)
                {
                    case "install":
                        if (!IsAdmin()) return Elevate(args);
                        Installer.Install(audit);
                        MessageBox.Show("Sentinel is installed and running.\n\nScripts and script hosts are blocked by policy and by the runtime guard. Nothing else to do.\n\nLog: " + Logger.LogFile,
                            "Sentinel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;

                    case "uninstall":
                        if (!IsAdmin()) return Elevate(args);
                        Installer.Uninstall();
                        MessageBox.Show("Sentinel removed. Policy values were reverted where Windows defaults are known.", "Sentinel");
                        return 0;

                    case "service":
                        ServiceBase.Run(new ShieldService(audit));
                        return 0;

                    case "nano":
                        // NanoAV engine alone, in the foreground (no service, no script shield).
                        if (!IsAdmin()) return Elevate(args);
                        NanoAV.NanoAVComServer.Start();
                        System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
                        return 0;

                    case "view":
                        if (args.Length > 1) Viewer.Show(args[1]);
                        return 0;

                    case "log":
                        Viewer.Show(Logger.LogFile);
                        return 0;

                    case "export-reg":
                        {
                            string outPath = args.Length > 1 ? args[1] : "Restrictions.reg";
                            File.WriteAllText(outPath, Policy.ExportReg(Policy.InstalledExe), new UTF8Encoding(false));
                            return 0;
                        }

                    default:
                        MessageBox.Show(
                            "Sentinel\n\n" +
                            "(no arguments)       install and start (asks for administrator once)\n" +
                            "install --audit     install, log only\n" +
                            "uninstall           remove\n" +
                            "nano                run only the NanoAV engine in the foreground\n" +
                            "log                 view the log\n" +
                            "export-reg <file>   write the policy as a .reg",
                            "Sentinel");
                        return 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Write("Fatal: " + ex);
                if (cmd != "service") MessageBox.Show("Error: " + ex.Message, "Sentinel", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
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
