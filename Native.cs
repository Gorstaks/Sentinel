using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sentinel
{
    /// <summary>Service control manager API. No sc.exe.</summary>
    internal static class Native
    {
        public const uint SC_MANAGER_ALL_ACCESS = 0xF003F;
        public const uint SERVICE_ALL_ACCESS = 0xF01FF;
        public const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
        public const uint SERVICE_WIN32_SHARE_PROCESS = 0x20;
        public const uint SERVICE_AUTO_START = 0x2;
        public const uint SERVICE_ERROR_NORMAL = 0x1;
        public const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
        public const uint SERVICE_CONTROL_STOP = 1;
        public const uint SERVICE_STOPPED = 1;
        public const uint SERVICE_CONFIG_DESCRIPTION = 1;
        public const uint SERVICE_CONFIG_FAILURE_ACTIONS = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct SERVICE_STATUS
        {
            public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SC_ACTION { public uint Type; public uint Delay; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SERVICE_FAILURE_ACTIONS
        {
            public uint dwResetPeriod;
            public IntPtr lpRebootMsg;
            public IntPtr lpCommand;
            public uint cActions;
            public IntPtr lpsaActions;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr OpenSCManagerW(string machine, string db, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateServiceW(IntPtr scm, string name, string display, uint access, uint type, uint start, uint err, string binPath, string group, IntPtr tag, string deps, string user, string pass);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool ChangeServiceConfigW(IntPtr svc, uint type, uint start, uint err, string binPath, string group, IntPtr tag, string deps, string user, string pass, string display);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool ChangeServiceConfig2W(IntPtr svc, uint level, IntPtr info);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool StartServiceW(IntPtr svc, uint argc, IntPtr argv);
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool ControlService(IntPtr svc, uint control, out SERVICE_STATUS status);
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool QueryServiceStatus(IntPtr svc, out SERVICE_STATUS status);
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool DeleteService(IntPtr svc);
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool CloseServiceHandle(IntPtr h);
    }

    internal static class ServiceInstaller
    {
        private static IntPtr OpenScm()
        {
            IntPtr scm = Native.OpenSCManagerW(null, null, Native.SC_MANAGER_ALL_ACCESS);
            if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            return scm;
        }

        private static void StopAndWait(IntPtr svc)
        {
            Native.SERVICE_STATUS st;
            Native.ControlService(svc, Native.SERVICE_CONTROL_STOP, out st);
            DateTime end = DateTime.UtcNow.AddSeconds(45); // the service gives its modules 15 s, then kills them
            while (DateTime.UtcNow < end)
            {
                if (!Native.QueryServiceStatus(svc, out st) || st.dwCurrentState == Native.SERVICE_STOPPED) return;
                Thread.Sleep(200);
            }
        }

        /// <summary>Stops the service if it exists. Returns false when it does not exist.</summary>
        public static bool Stop(string name)
        {
            IntPtr scm = OpenScm();
            try
            {
                IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_ALL_ACCESS);
                if (svc == IntPtr.Zero) return false;
                StopAndWait(svc);
                Native.CloseServiceHandle(svc);
                return true;
            }
            finally { Native.CloseServiceHandle(scm); }
        }

        public static void Delete(string name)
        {
            IntPtr scm = OpenScm();
            try
            {
                IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_ALL_ACCESS);
                if (svc == IntPtr.Zero) return;
                StopAndWait(svc);
                Native.DeleteService(svc);
                Native.CloseServiceHandle(svc);
            }
            finally { Native.CloseServiceHandle(scm); }
        }

        /// <summary>
        /// Creates or updates an auto-start SYSTEM service with restart-on-crash. Share-process services with the same
        /// binary path run in one process.
        /// </summary>
        public static void Install(string name, string display, string description, string binPath)
        {
            IntPtr scm = OpenScm();
            try
            {
                IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_ALL_ACCESS);
                if (svc == IntPtr.Zero)
                {
                    svc = Native.CreateServiceW(scm, name, display, Native.SERVICE_ALL_ACCESS,
                        Native.SERVICE_WIN32_SHARE_PROCESS, Native.SERVICE_AUTO_START, Native.SERVICE_ERROR_NORMAL,
                        binPath, null, IntPtr.Zero, null, null, null);
                    if (svc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                else if (!Native.ChangeServiceConfigW(svc, Native.SERVICE_WIN32_SHARE_PROCESS, Native.SERVICE_AUTO_START, Native.SERVICE_NO_CHANGE,
                    binPath, null, IntPtr.Zero, null, null, null, display))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                SetDescription(svc, description);
                SetRecovery(svc);
                Native.CloseServiceHandle(svc);
            }
            finally { Native.CloseServiceHandle(scm); }
        }

        public static void Start(string name)
        {
            IntPtr scm = OpenScm();
            try
            {
                IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_ALL_ACCESS);
                if (svc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    if (!Native.StartServiceW(svc, 0, IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != 1056) throw new Win32Exception(err); // 1056 = already running
                    }
                }
                finally { Native.CloseServiceHandle(svc); }
            }
            finally { Native.CloseServiceHandle(scm); }
        }

        private static void SetDescription(IntPtr svc, string text)
        {
            IntPtr p = Marshal.StringToHGlobalUni(text);
            IntPtr info = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(info, p);
                Native.ChangeServiceConfig2W(svc, Native.SERVICE_CONFIG_DESCRIPTION, info);
            }
            finally { Marshal.FreeHGlobal(info); Marshal.FreeHGlobal(p); }
        }

        private static void SetRecovery(IntPtr svc)
        {
            const uint SC_ACTION_RESTART = 1;
            Native.SC_ACTION[] acts = new Native.SC_ACTION[3];
            for (int i = 0; i < acts.Length; i++) { acts[i].Type = SC_ACTION_RESTART; acts[i].Delay = 1000; }
            int sz = Marshal.SizeOf(typeof(Native.SC_ACTION));
            IntPtr arr = Marshal.AllocHGlobal(sz * acts.Length);
            IntPtr info = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.SERVICE_FAILURE_ACTIONS)));
            try
            {
                for (int i = 0; i < acts.Length; i++) Marshal.StructureToPtr(acts[i], new IntPtr(arr.ToInt64() + i * sz), false);
                Native.SERVICE_FAILURE_ACTIONS fa = new Native.SERVICE_FAILURE_ACTIONS();
                fa.dwResetPeriod = 86400;
                fa.cActions = (uint)acts.Length;
                fa.lpsaActions = arr;
                Marshal.StructureToPtr(fa, info, false);
                Native.ChangeServiceConfig2W(svc, Native.SERVICE_CONFIG_FAILURE_ACTIONS, info);
            }
            finally { Marshal.FreeHGlobal(info); Marshal.FreeHGlobal(arr); }
        }
    }
}
