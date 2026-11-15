using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Switch2XInput
{
    internal static class Native
    {
        internal static readonly IntPtr InvalidHandle = new IntPtr(-1);
        private static bool loaded;
        internal static void LoadLibraries()
        {
            lock (typeof(Native))
            {
                if (loaded) return;
                if (IntPtr.Size != 8) throw new PlatformNotSupportedException(L.T("error.windows64"));
                string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "native");
                foreach (string name in new[] { "libusb-1.0.dll", "ViGEmClient.dll" })
                    if (LoadLibraryEx(Path.Combine(directory, name), IntPtr.Zero, 0x1100) == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("error.library",name));
                loaded = true;
            }
        }
        [StructLayout(LayoutKind.Sequential)] internal struct InterfaceData
        { public uint Size; public Guid Guid; public uint Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] internal struct Overlapped
        { public UIntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr Event; }
        [StructLayout(LayoutKind.Sequential)] internal struct Endpoint
        {
            public byte Length, Type, Address, Attributes; public ushort Packet;
            public byte Interval, Refresh, Synch; public IntPtr Extra; public int ExtraLength;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Alternate
        {
            public byte Length, Type, Number, AlternateSetting, Endpoints, Class, Subclass, Protocol, String;
            public IntPtr Endpoint, Extra; public int ExtraLength;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct UsbInterface
        { public IntPtr Alternate; public int Count; }
        [StructLayout(LayoutKind.Sequential)] internal struct Configuration
        {
            public byte Length, Type; public ushort Total;
            public byte Count, Value, String, Attributes, Power;
            public IntPtr Interface, Extra; public int ExtraLength;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true, EntryPoint="LoadLibraryExW")]
        private static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
        [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        internal static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr devices, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr devices, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
        [DllImport("setupapi.dll")] internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        internal static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        internal static extern IntPtr CreateEventW(IntPtr security, bool manual, bool initial, string name);
        [DllImport("kernel32.dll", SetLastError=true)]
        internal static extern bool ReadFile(IntPtr handle, IntPtr buffer, uint count, out uint read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError=true)]
        internal static extern bool GetOverlappedResult(IntPtr handle, IntPtr overlapped, out uint count, bool wait);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
        [DllImport("kernel32.dll")] internal static extern bool ResetEvent(IntPtr handle);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll",SetLastError=true)] internal static extern bool ChangeWindowMessageFilterEx(IntPtr window,uint message,uint action,IntPtr change);

        private const string Usb = "libusb-1.0.dll", Vigem = "ViGEmClient.dll";
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern int libusb_init(out IntPtr context);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern void libusb_exit(IntPtr context);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr libusb_open_device_with_vid_pid(IntPtr context, ushort vendor, ushort product);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr libusb_get_device(IntPtr handle);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern int libusb_get_config_descriptor(IntPtr device, byte index, out IntPtr config);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern void libusb_free_config_descriptor(IntPtr config);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern int libusb_claim_interface(IntPtr handle, int index);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern int libusb_release_interface(IntPtr handle, int index);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern void libusb_close(IntPtr handle);
        [DllImport(Usb, CallingConvention=CallingConvention.Cdecl)] internal static extern int libusb_bulk_transfer(IntPtr handle, byte endpoint, [In,Out] byte[] buffer, int count, out int transferred, uint timeout);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr vigem_alloc();
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern uint vigem_connect(IntPtr client);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern void vigem_disconnect(IntPtr client);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern void vigem_free(IntPtr client);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr vigem_target_x360_alloc();
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern void vigem_target_free(IntPtr target);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern uint vigem_target_add(IntPtr client, IntPtr target);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern uint vigem_target_remove(IntPtr client, IntPtr target);
        [DllImport(Vigem, CallingConvention=CallingConvention.Cdecl)] internal static extern uint vigem_target_x360_update(IntPtr client, IntPtr target, GamepadReport report);
    }
}
