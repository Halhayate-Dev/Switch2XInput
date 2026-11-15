using System;
using System.IO;

namespace Switch2XInput
{
    internal interface IXboxOutput : IDisposable
    { void Attach(); void Update(GamepadReport report); void Detach(); }

    internal sealed class XboxOutput : IXboxOutput
    {
        private IntPtr client, target;
        private bool added;
        internal XboxOutput()
        {
            Native.LoadLibraries();
            try
            {
                client = Native.vigem_alloc();
                if (client == IntPtr.Zero) throw new IOException(L.T("error.xboxInitialize"));
                Check(Native.vigem_connect(client));
            }
            catch { Dispose(); throw; }
        }
        private static void Check(uint status)
        {
            if (status == 0x20000000) return;
            if (status == 0xe0000001) throw new IOException(L.T("error.outputDriver"));
            if (status == 0xe0000002) throw new IOException(L.T("error.xboxSlots"));
            throw new IOException(L.T("error.xboxConnect",status.ToString("X8")));
        }
        public void Attach()
        {
            if (added) return;
            target = Native.vigem_target_x360_alloc();
            if (target == IntPtr.Zero) throw new IOException(L.T("error.xboxCreate"));
            try { Check(Native.vigem_target_add(client, target)); added = true; Update(new GamepadReport()); }
            catch { Detach(); throw; }
        }
        public void Update(GamepadReport report)
        { if (added) Check(Native.vigem_target_x360_update(client, target, report)); }
        public void Detach()
        {
            if (target == IntPtr.Zero) return;
            try
            {
                if (added)
                {
                    try { Update(new GamepadReport()); } catch (IOException) { }
                    finally { Native.vigem_target_remove(client, target); added = false; }
                }
            }
            finally { Native.vigem_target_free(target); target = IntPtr.Zero; }
        }
        public void Dispose()
        {
            try { Detach(); }
            finally
            {
                if (client != IntPtr.Zero)
                { Native.vigem_disconnect(client); Native.vigem_free(client); client = IntPtr.Zero; }
            }
        }
    }
}
