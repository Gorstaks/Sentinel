using System;
using System.ServiceProcess;

namespace ScriptKiddieShield
{
    /// <summary>
    /// The one Sentinel service. Starts the script shield (policy + runtime guard) and the NanoAV
    /// engine (file, memory, network, DNS and behaviour monitoring) side by side.
    /// </summary>
    internal sealed class ShieldService : ServiceBase
    {
        public const string Name = "Sentinel";
        private readonly bool _audit;
        private Shield _shield;

        public ShieldService(bool audit)
        {
            _audit = audit;
            ServiceName = Name;
            CanStop = true;
            CanShutdown = true;
            AutoLog = false;
        }

        protected override void OnStart(string[] args)
        {
            _shield = new Shield(_audit);
            // Every shield block is also written to the NanoAV log so both histories show the event.
            Shield.Blocked += delegate (string line) { try { NanoAV.Logger.Log("[Shield] " + line); } catch { } };
            _shield.Start();

            try { NanoAV.NanoAVComServer.Start(); }
            catch (Exception ex) { Logger.Write("NanoAV failed to start: " + ex.Message); }
        }

        protected override void OnStop()
        {
            try { NanoAV.NanoAVComServer.Stop(); } catch { }
            if (_shield != null) _shield.Dispose();
        }

        protected override void OnShutdown()
        {
            OnStop();
        }
    }
}
