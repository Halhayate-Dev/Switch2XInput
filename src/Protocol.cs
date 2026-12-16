// USB protocol adapted from SDL 3.4.18 (zlib); see licenses/SDL.txt.
using System;
using System.Runtime.InteropServices;

namespace Switch2XInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct GamepadReport
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    public sealed class AxisCalibration
    {
        public readonly int Center, Positive, Negative;
        public AxisCalibration(int center, int positive, int negative)
        { Center = center; Positive = positive; Negative = negative; }
        public static AxisCalibration Default { get { return new AxisCalibration(2048, 2047, 2048); } }
        public short Convert(int value)
        {
            int delta = value - Center;
            double scaled = delta >= 0 ? delta / (double)Positive * 32767 : delta / (double)Negative * 32768;
            return (short)Math.Max(-32768, Math.Min(32767, Math.Round(scaled)));
        }
    }

    public static class Protocol
    {
        private static readonly int[,] Bindings = {
            {5,1,0x8000},{5,2,0x4000},{5,4,0x2000},{5,8,0x1000},{5,64,0x200},
            {6,1,0x20},{6,2,0x10},{6,4,0x80},{6,8,0x40},{6,16,0x400},
            {7,1,2},{7,2,1},{7,4,8},{7,8,4},{7,64,0x100}
        };
        public static int PairX(byte[] data, int offset)
        { return data[offset] | ((data[offset + 1] & 15) << 8); }
        public static int PairY(byte[] data, int offset)
        { return (data[offset + 1] >> 4) | (data[offset + 2] << 4); }
        public static AxisCalibration[] DefaultCalibration()
        { return new[] { AxisCalibration.Default, AxisCalibration.Default, AxisCalibration.Default, AxisCalibration.Default }; }
        public static AxisCalibration[] Calibration(byte[] data, int offset)
        {
            if (data == null || offset < 0 || data.Length - offset < 9) throw new ArgumentException(L.T("error.calibrationShort"));
            int[] center = { PairX(data, offset), PairY(data, offset) };
            int[] positive = { PairX(data, offset + 3), PairY(data, offset + 3) };
            int[] negative = { PairX(data, offset + 6), PairY(data, offset + 6) };
            foreach (int[] values in new[] { center, positive, negative })
                foreach (int value in values)
                    if (value <= 64 || value >= 4095) throw new ArgumentException(L.T("error.calibrationRange"));
            return new[] { new AxisCalibration(center[0], positive[0], negative[0]), new AxisCalibration(center[1], positive[1], negative[1]) };
        }
        private static void Deadzone(ref short x, ref short y, double deadzone)
        {
            double nx = x / 32768.0, ny = y / 32768.0;
            double magnitude = Math.Sqrt(nx * nx + ny * ny);
            if (magnitude <= deadzone) { x = y = 0; return; }
            double factor = (Math.Min(magnitude, 1) - deadzone) / (1 - deadzone) / magnitude;
            x = Clamp(nx * factor * 32768); y = Clamp(ny * factor * 32768);
        }
        private static short Clamp(double value)
        { return (short)Math.Max(-32768, Math.Min(32767, Math.Round(value))); }
        public static bool TryDecode(byte[] data, AxisCalibration[] calibration, bool labels, int deadzonePercent, out GamepadReport report)
        {
            report = new GamepadReport();
            if (data == null || data.Length < 64 || data[0] != 5) return false;
            if (deadzonePercent < 0 || deadzonePercent > 50) throw new ArgumentOutOfRangeException("deadzonePercent");
            if (calibration == null || calibration.Length != 4) throw new ArgumentException(L.T("error.calibrationAxes"));
            int buttons = 0;
            for (int i = 0; i < Bindings.GetLength(0); i++)
                if ((data[Bindings[i, 0]] & Bindings[i, 1]) != 0) buttons |= Bindings[i, 2];
            report.Buttons = FaceLayout((ushort)buttons,labels);
            report.LeftTrigger = (byte)((data[7] & 128) != 0 ? 255 : 0);
            report.RightTrigger = (byte)((data[5] & 128) != 0 ? 255 : 0);
            report.LeftX = calibration[0].Convert(PairX(data, 11));
            report.LeftY = calibration[1].Convert(PairY(data, 11));
            report.RightX = calibration[2].Convert(PairX(data, 14));
            report.RightY = calibration[3].Convert(PairY(data, 14));
            Deadzone(ref report.LeftX, ref report.LeftY, deadzonePercent / 100.0);
            Deadzone(ref report.RightX, ref report.RightY, deadzonePercent / 100.0);
            return true;
        }
        internal static ushort FaceLayout(ushort physical,bool labels)
        {
            int buttons=physical;
            if (!labels) buttons = (buttons & 0x0fff) | ((buttons & 0x1000) << 1) | ((buttons & 0x2000) >> 1)
                | ((buttons & 0x4000) << 1) | ((buttons & 0x8000) >> 1);
            return (ushort)buttons;
        }
        public static readonly byte[][] InitCommands = {
            Hex("07 91 00 01 00 00 00 00"),
            Hex("0c 91 00 02 00 04 00 00 27 00 00 00"),
            Hex("11 91 00 01 00 00 00 00"),
            Hex("0a 91 00 08 00 14 00 00 01 ff ff ff ff ff ff ff ff 35 00 46 00 00 00 00 00 00 00 00"),
            Hex("0c 91 00 04 00 04 00 00 27 00 00 00"),
            Hex("01 91 00 0c 00 00 00 00"), Hex("01 91 00 01 00 00 00 00"),
            Hex("08 91 00 02 00 04 00 00 01 00 00 00"),
            Hex("03 91 00 0a 00 04 00 00 05 00 00 00"),
            Hex("03 91 00 0d 00 08 00 00 01 00 ff ff ff ff ff ff")
        };
        public static byte[] Hex(string text)
        {
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            byte[] result = new byte[parts.Length];
            for (int i = 0; i < result.Length; i++) result[i] = System.Convert.ToByte(parts[i], 16);
            return result;
        }
        public static string ButtonNames(ushort buttons)
        {
            string[] names = { "↑", "↓", "←", "→", "Start", "Back", "LS", "RS", "LB", "RB", "Home", "", "A", "B", "X", "Y" };
            var result = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 16; i++) if ((buttons & (1 << i)) != 0 && names[i].Length > 0) result.Add(names[i]);
            return result.Count == 0 ? L.T("input.none") : string.Join("  ", result.ToArray());
        }
    }
}
