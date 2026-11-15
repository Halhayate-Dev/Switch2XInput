using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Switch2XInput
{
    internal sealed class HidReader : IDisposable
    {
        private IntPtr handle, completion, buffer, overlapped;
        private bool pending;
        internal static List<string> Paths()
        {
            Guid guid = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
            IntPtr devices = Native.SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (devices == Native.InvalidHandle) throw new Win32Exception(Marshal.GetLastWin32Error());
            var result = new List<string>();
            try
            {
                for (uint index = 0; ; index++)
                {
                    var info = new Native.InterfaceData { Size = (uint)Marshal.SizeOf(typeof(Native.InterfaceData)) };
                    if (!Native.SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref guid, index, ref info))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 259) break;
                        throw new Win32Exception(error);
                    }
                    uint required;
                    Native.SetupDiGetDeviceInterfaceDetailW(devices, ref info, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required < 8 || required > 65536) throw new IOException(L.T("error.deviceInfoSize"));
                    IntPtr detail = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetailW(devices, ref info, detail, required, out required, IntPtr.Zero))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        string lower = path.ToLowerInvariant();
                        if (lower.Contains("vid_057e&pid_2069") && lower.Contains("mi_00")) result.Add(path);
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(devices); }
            return result;
        }
        internal HidReader(string path)
        {
            try
            {
                handle = Native.CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                if (handle == Native.InvalidHandle)
                { handle = IntPtr.Zero; throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("error.hidOpen")); }
                completion = Native.CreateEventW(IntPtr.Zero, true, false, null);
                if (completion == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                buffer = Marshal.AllocHGlobal(64);
                // Both allocations stay at fixed addresses until the pending native I/O completes.
                overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.Overlapped)));
                Marshal.StructureToPtr(new Native.Overlapped { Event = completion }, overlapped, false);
            }
            catch { Dispose(); throw; }
        }
        internal byte[] Read(uint timeout)
        {
            uint count;
            if (!pending)
            {
                Native.ResetEvent(completion);
                if (Native.ReadFile(handle, buffer, 64, out count, overlapped)) return Copy(count);
                int error = Marshal.GetLastWin32Error();
                if (error != 997) throw new Win32Exception(error, L.T("status.usbDisconnected"));
                pending = true;
            }
            uint status = Native.WaitForSingleObject(completion, timeout);
            if (status == 258) return null;
            if (status != 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            pending = false;
            if (!Native.GetOverlappedResult(handle, overlapped, out count, false))
                throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("status.usbDisconnected"));
            return Copy(count);
        }
        private byte[] Copy(uint count)
        {
            if (count > 64) throw new IOException(L.T("error.usbInputSize"));
            var result = new byte[count]; Marshal.Copy(buffer, result, 0, (int)count); return result;
        }
        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                if (pending)
                {
                    Native.CancelIoEx(handle, overlapped);
                    uint count;
                    Native.GetOverlappedResult(handle, overlapped, out count, true);
                    pending = false;
                }
                Native.CloseHandle(handle); handle = IntPtr.Zero;
            }
            if (completion != IntPtr.Zero) { Native.CloseHandle(completion); completion = IntPtr.Zero; }
            if (overlapped != IntPtr.Zero) { Marshal.FreeHGlobal(overlapped); overlapped = IntPtr.Zero; }
            if (buffer != IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; }
        }
    }

    internal interface IInputDevice : IDisposable
    {
        AxisCalibration[] Calibration { get; }
        string CalibrationSource { get; }
        byte[] Read(uint timeout);
    }

    internal sealed class UsbController : IInputDevice
    {
        private IntPtr context, handle;
        private bool claimed;
        private HidReader reader;
        private byte incoming, outgoing;
        private readonly CancellationToken token;
        public AxisCalibration[] Calibration { get; private set; }
        public string CalibrationSource { get; private set; }
        internal UsbController(CancellationToken cancellation)
        {
            token = cancellation;
            Calibration = Protocol.DefaultCalibration();
            try
            {
                Native.LoadLibraries();
                token.ThrowIfCancellationRequested();
                List<string> paths = HidReader.Paths();
                if (paths.Count != 1) throw new IOException(paths.Count == 0 ? L.T("status.connectUsb") : L.T("error.multipleControllers"));
                Check(Native.libusb_init(out context), L.T("usb.prepare"));
                handle = Native.libusb_open_device_with_vid_pid(context, 0x057e, 0x2069);
                if (handle == IntPtr.Zero) throw new IOException(L.T("error.usbOpen"));
                FindEndpoints();
                Check(Native.libusb_claim_interface(handle, 1), L.T("usb.claim"));
                claimed = true;
                reader = new HidReader(paths[0]);
                ReadCalibration();
                foreach (byte[] command in Protocol.InitCommands) Exchange(command, 64);
            }
            catch { Dispose(); throw; }
        }
        private static T Structure<T>(IntPtr pointer) where T : struct
        { return (T)Marshal.PtrToStructure(pointer, typeof(T)); }
        private void FindEndpoints()
        {
            IntPtr pointer;
            Check(Native.libusb_get_config_descriptor(Native.libusb_get_device(handle), 0, out pointer), L.T("usb.configuration"));
            try
            {
                var config = Structure<Native.Configuration>(pointer);
                if (config.Count > 32 || config.Interface == IntPtr.Zero) throw new IOException(L.T("error.usbConfigurationRead"));
                for (int i = 0; i < config.Count; i++)
                {
                    var iface = Structure<Native.UsbInterface>(IntPtr.Add(config.Interface, i * Marshal.SizeOf(typeof(Native.UsbInterface))));
                    if (iface.Count < 0 || iface.Count > 16 || iface.Alternate == IntPtr.Zero) throw new IOException(L.T("error.usbConfiguration"));
                    for (int j = 0; j < iface.Count; j++)
                    {
                        var alt = Structure<Native.Alternate>(IntPtr.Add(iface.Alternate, j * Marshal.SizeOf(typeof(Native.Alternate))));
                        if (alt.Number != 1) continue;
                        if (alt.Endpoints > 32 || alt.Endpoint == IntPtr.Zero) throw new IOException(L.T("error.usbEndpoint"));
                        for (int k = 0; k < alt.Endpoints; k++)
                        {
                            var ep = Structure<Native.Endpoint>(IntPtr.Add(alt.Endpoint, k * Marshal.SizeOf(typeof(Native.Endpoint))));
                            if ((ep.Attributes & 3) != 2) continue;
                            if ((ep.Address & 128) != 0) incoming = ep.Address; else outgoing = ep.Address;
                        }
                    }
                }
                if (incoming == 0 || outgoing == 0) throw new IOException(L.T("error.usbInitEndpoint"));
            }
            finally { Native.libusb_free_config_descriptor(pointer); }
        }
        private static void Check(int result, string action)
        { if (result < 0) throw new IOException(L.T("error.usbAction",action,result)); }
        private byte[] Exchange(byte[] command, int expected)
        {
            token.ThrowIfCancellationRequested();
            int transferred;
            Check(Native.libusb_bulk_transfer(handle, outgoing, command, command.Length, out transferred, 1000), L.T("usb.sendCommand"));
            if (transferred != command.Length) throw new IOException(L.T("error.usbShortWrite"));
            using (var result = new MemoryStream())
            {
                while (result.Length < expected)
                {
                    token.ThrowIfCancellationRequested();
                    int size = Math.Min(64, expected - (int)result.Length);
                    var chunk = new byte[size];
                    int status = Native.libusb_bulk_transfer(handle, incoming, chunk, size, out transferred, 100);
                    if (status == -7) break;
                    Check(status, L.T("usb.readResponse"));
                    result.Write(chunk, 0, transferred);
                    if (transferred < size) break;
                }
                return result.ToArray();
            }
        }
        private void ReadCalibration()
        {
            uint[,] addresses = { {0x13080, 0x1fc040}, {0x130c0, 0x1fc080} };
            string[] sources = { L.T("calibration.default"), L.T("calibration.default") };
            for (int side = 0; side < 2; side++) for (int kind = 0; kind < 2; kind++)
            {
                byte[] command = Protocol.Hex("02 91 00 01 00 08 00 00 00 00 00 00 00 00 00 00");
                Array.Copy(BitConverter.GetBytes(addresses[side, kind]), 0, command, 12, 4);
                byte[] response = Exchange(command, 80);
                if (response.Length != 80 || response[0] != 2) continue;
                if (kind == 1 && (response[16] != 0xb2 || response[17] != 0xa1)) continue;
                try
                {
                    var values = Protocol.Calibration(response, 16 + (kind == 0 ? 0x28 : 2));
                    Calibration[side * 2] = values[0]; Calibration[side * 2 + 1] = values[1];
                    sources[side] = kind == 0 ? L.T("calibration.factory") : L.T("calibration.user");
                }
                catch (ArgumentException) { }
            }
            CalibrationSource = L.T("calibration.sides",sources[0],sources[1]);
        }
        public byte[] Read(uint timeout) { return reader.Read(timeout); }
        public void Dispose()
        {
            if (reader != null) { reader.Dispose(); reader = null; }
            if (handle != IntPtr.Zero)
            {
                if (claimed) { Native.libusb_release_interface(handle, 1); claimed = false; }
                Native.libusb_close(handle); handle = IntPtr.Zero;
            }
            if (context != IntPtr.Zero) { Native.libusb_exit(context); context = IntPtr.Zero; }
        }
    }
}
