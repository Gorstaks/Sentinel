using System;
using System.Collections.Generic;
using System.IO;
using System.ServiceProcess;
using System.Threading;

namespace Sentinel
{
    /// <summary>
    /// One service per hosted module, all in the shared Sentinel.exe process (SERVICE_WIN32_SHARE_PROCESS), so Task
    /// Manager shows one Sentinel process that expands to the module services. Each module's exe runs in its own
    /// AppDomain in this process; there are no child processes.
    /// On stop the service sets the module's event Global\Sentinel.Stop.&lt;Name&gt;, waits 15 seconds for the module to
    /// return, then unloads its AppDomain. A module that returns on its own is restarted after 5 seconds, backing off to
    /// 60 seconds while it keeps failing fast.
    /// </summary>
    internal sealed class ModuleService : ServiceBase
    {
        private readonly Module _module;
        private readonly string _stopName;
        private EventWaitHandle _stop;
        private Thread _thread;
        private AppDomain _domain;
        private readonly object _lock = new object();

        public ModuleService(Module module)
        {
            _module = module;
            _stopName = @"Global\Sentinel.Stop." + module.Name;
            ServiceName = module.ServiceName;
            CanStop = true;
            CanShutdown = true;
            AutoLog = false;
        }

        /// <summary>Runs the service dispatcher for every hosted module installed under %ProgramFiles%\Sentinel\modules.</summary>
        public static void RunAll()
        {
            List<ServiceBase> services = new List<ServiceBase>();
            foreach (Module m in Module.Find(Program.ModulesDir))
                if (m.HostArgs != null) services.Add(new ModuleService(m));
            if (services.Count == 0)
            {
                Program.Log("Service start: no hosted modules in " + Program.ModulesDir);
                return;
            }
            ServiceBase.Run(services.ToArray());
        }

        protected override void OnStart(string[] args)
        {
            bool created;
            _stop = new EventWaitHandle(false, EventResetMode.ManualReset, _stopName, out created);
            _stop.Reset();
            _thread = new Thread(Supervise);
            _thread.IsBackground = true;
            _thread.Name = "Sentinel." + _module.Name;
            _thread.Start();
        }

        protected override void OnStop()
        {
            RequestAdditionalTime(30000);
            _stop.Set();
            if (_thread != null && !_thread.Join(TimeSpan.FromSeconds(15)))
            {
                Program.Log(_module.Name + " did not stop within 15 s; unloading it");
                UnloadDomain();
                _thread.Join(TimeSpan.FromSeconds(5));
            }
            Program.Log(_module.Name + " stopped");
        }

        protected override void OnShutdown()
        {
            OnStop();
        }

        private void Supervise()
        {
            TimeSpan delay = TimeSpan.FromSeconds(5);
            while (!_stop.WaitOne(0))
            {
                DateTime started = DateTime.UtcNow;
                int code = 0;
                try
                {
                    AppDomainSetup setup = new AppDomainSetup();
                    setup.ApplicationBase = Path.GetDirectoryName(_module.Exe);
                    setup.ApplicationName = _module.Name;
                    if (File.Exists(_module.Exe + ".config")) setup.ConfigurationFile = _module.Exe + ".config";
                    AppDomain domain = AppDomain.CreateDomain("Sentinel." + _module.Name, null, setup);
                    lock (_lock) _domain = domain;
                    Program.Log(_module.Name + " started in the Sentinel process");
                    code = domain.ExecuteAssembly(_module.Exe, HostArguments());
                }
                catch (AppDomainUnloadedException) { return; } // unloaded by OnStop
                catch (ThreadAbortException) { Thread.ResetAbort(); return; }
                catch (Exception ex)
                {
                    code = -1;
                    Program.Log(_module.Name + " failed: " + ex);
                }
                finally
                {
                    UnloadDomain();
                }

                if (_stop.WaitOne(0)) return;
                delay = DateTime.UtcNow - started > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(5)
                    : TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
                Program.Log(_module.Name + " returned " + code + "; restarting in " + (int)delay.TotalSeconds + " s");
                if (_stop.WaitOne(delay)) return;
            }
        }

        private string[] HostArguments()
        {
            List<string> list = new List<string>(_module.HostArgs.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            list.Add("--stop-event");
            list.Add(_stopName);
            return list.ToArray();
        }

        private void UnloadDomain()
        {
            AppDomain d;
            lock (_lock) { d = _domain; _domain = null; }
            if (d == null) return;
            try { AppDomain.Unload(d); }
            catch (Exception ex) { Program.Log(_module.Name + ": could not unload: " + ex.Message); }
        }
    }
}
