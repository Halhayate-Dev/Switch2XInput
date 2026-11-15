using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Security.Principal;

namespace Switch2XInput
{
    internal sealed class InstanceGate : IDisposable
    {
        private readonly Mutex mutex;
        private bool owned;
        internal InstanceGate(string name)
        { try { mutex = new Mutex(false,name); } catch (UnauthorizedAccessException) { mutex = null; } }
        internal bool Enter(int timeout)
        {
            if (mutex == null) return false;
            try { owned = mutex.WaitOne(timeout); }
            catch (AbandonedMutexException) { owned = true; }
            return owned;
        }
        public void Dispose() { if (owned) { mutex.ReleaseMutex(); owned = false; } if (mutex != null) mutex.Dispose(); }
    }

    internal static class AppPrivileges
    {
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr OpenProcess(uint access,bool inherit,uint id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [DllImport("advapi32.dll",SetLastError=true)] private static extern bool GetTokenInformation(IntPtr token,int kind,out int elevation,int size,out int needed);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [DllImport("user32.dll")] private static extern short GetKeyState(int key);
        internal static readonly bool Elevated = ReadElevation(GetCurrentProcess()) == true;
        internal static string UserSid { get { using (var identity = WindowsIdentity.GetCurrent()) return identity.User.Value; } }
        internal static bool CanElevate
        {
            get
            {
                if (Elevated) return true;
                IntPtr token;
                if (!OpenProcessToken(GetCurrentProcess(),8,out token)) return false;
                try { int value,needed; return GetTokenInformation(token,18,out value,4,out needed) && value == 3; }
                finally { CloseHandle(token); }
            }
        }
        private static bool? ReadElevation(IntPtr process)
        {
            IntPtr token;
            if (!OpenProcessToken(process,8,out token)) return null;
            try
            {
                int value,needed;
                return GetTokenInformation(token,20,out value,4,out needed) ? (bool?)(value != 0) : null;
            }
            finally { CloseHandle(token); }
        }
        internal static bool? ForegroundElevated()
        {
            uint id; GetWindowThreadProcessId(GetForegroundWindow(),out id);
            if (id == 0) return null;
            IntPtr process = OpenProcess(0x1000,false,id);
            if (process == IntPtr.Zero) return null;
            try { return ReadElevation(process); }
            finally { CloseHandle(process); }
        }
        internal static void CheckKeyboardPermission()
        {
            if (!Elevated && ForegroundElevated() == true)
                throw new IOException(L.T("error.targetElevated"));
        }
        internal static void CheckDesktopUser(IntPtr window)
        {
            uint id;GetWindowThreadProcessId(window,out id);
            IntPtr process=OpenProcess(0x1000,false,id),token=IntPtr.Zero;
            try
            {
                if(process==IntPtr.Zero||ReadElevation(process)!=false||!OpenProcessToken(process,8,out token))
                    throw new IOException(L.T("error.explorerNormal"));
                using(var identity=new WindowsIdentity(token))if(identity.User.Value!=UserSid)
                    throw new IOException(L.T("error.explorerUser"));
            }
            finally{if(token!=IntPtr.Zero)CloseHandle(token);if(process!=IntPtr.Zero)CloseHandle(process);}
        }
        internal static bool NumLock { get { return (GetKeyState(0x90) & 1) != 0; } }
        internal static void SetNumLock(bool enabled)
        {
            SetNumLock(enabled, NumLock, new WindowsKeyboardSender());
        }
        internal static void SetNumLock(bool enabled, bool current, IKeyboardSender keyboard)
        {
            if (enabled == current) return;
            if (keyboard.IsDown(0x90)) throw new IOException(L.T("error.numlockHeld"));
            keyboard.Down(0x90);
            keyboard.Up(0x90);
        }
    }
}
