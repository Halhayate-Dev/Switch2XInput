using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace Switch2XInput
{
    [DataContract]
    public enum BindingKind { [EnumMember] None, [EnumMember] Gamepad, [EnumMember] Keyboard }

    [DataContract]
    public sealed class ButtonBinding
    {
        [DataMember] public BindingKind Kind { get; set; }
        [DataMember] public string GamepadButton { get; set; }
        // Keep the first target in the original field so single-button files
        // round-trip unchanged and older readers can still use the first button.
        [DataMember(EmitDefaultValue=false)] public string[] AdditionalButtons { get; set; }
        [DataMember] public int KeyCode { get; set; }
        [DataMember] public int Modifiers { get; set; }
        public ButtonBinding() { GamepadButton = "A"; KeyCode = 32; }
        [OnDeserializing] private void Defaults(StreamingContext context) { GamepadButton = "A"; KeyCode = 32; }
        public ButtonBinding Copy()
        {
            var copy=(ButtonBinding)MemberwiseClone();
            if(AdditionalButtons!=null)copy.AdditionalButtons=(string[])AdditionalButtons.Clone();
            return copy;
        }
        public void Validate()
        {
            if (!Enum.IsDefined(typeof(BindingKind), Kind)) throw new InvalidDataException(L.T("error.bindingKind"));
            if (Kind == BindingKind.Gamepad && !BindingCatalog.PadTargets.Contains(GamepadButton)) throw new InvalidDataException(L.T("error.gamepadTarget"));
            if (AdditionalButtons!=null)
            {
                if (Kind!=BindingKind.Gamepad) throw new InvalidDataException(L.T("error.gamepadTarget"));
                var used=new HashSet<string>{GamepadButton};
                foreach(string target in AdditionalButtons)
                    if(!BindingCatalog.PadTargets.Contains(target) || !used.Add(target))
                        throw new InvalidDataException(L.T("error.gamepadTarget"));
            }
            if (Kind == BindingKind.Keyboard && !BindingCatalog.ValidKey(KeyCode)) throw new InvalidDataException(L.T("error.keyTarget"));
            if (Modifiers < 0 || Modifiers > 7) throw new InvalidDataException(L.T("error.modifiers"));
        }
    }

    internal static class BindingCatalog
    {
        internal static readonly string[] PadTargets = { "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS", "↑", "↓", "←", "→", "Home" };
        internal static readonly ushort[] PadMasks = { 0x1000,0x2000,0x4000,0x8000,0x100,0x200,0,0,0x20,0x10,0x40,0x80,1,2,4,8,0x400 };
        internal static bool ValidKey(int key) { return key >= 8 && key <= 254 && key != 91 && key != 92 && key != 255; }
        internal static bool Modifier(int key) { return key == 16 || key == 17 || key == 18 || (key >= 160 && key <= 165); }
        internal static string KeyName(int key)
        {
            if (key >= 65 && key <= 90) return ((char)key).ToString();
            if (key >= 48 && key <= 57) return ((char)key).ToString();
            if (key >= 112 && key <= 135) return "F" + (key - 111);
            if (key >= 96 && key <= 105) return L.T("key.numpadPrefix") + (key - 96);
            switch (key)
            {
                case 8:return L.T("key.backspace");case 9:return L.T("key.tab");case 13:return L.T("key.enter");
                case 16:return L.T("key.shift");case 17:return L.T("key.ctrl");case 18:return L.T("key.alt");
                case 21:return L.T("key.kana");case 28:return L.T("key.convert");case 29:return L.T("key.nonConvert");
                case 27:return L.T("key.esc");case 32:return L.T("key.space");case 33:return L.T("key.pageup");case 34:return L.T("key.pagedown");
                case 35:return L.T("key.end");case 36:return L.T("key.home");case 37:return "←";case 38:return "↑";case 39:return "→";case 40:return "↓";
                case 45:return L.T("key.insert");case 46:return L.T("key.delete");
                case 160:return L.T("key.leftShift");case 161:return L.T("key.rightShift");case 162:return L.T("key.leftCtrl");case 163:return L.T("key.rightCtrl");case 164:return L.T("key.leftAlt");case 165:return L.T("key.rightAlt");
                default: return Enum.IsDefined(typeof(Keys), key) ? ((Keys)key).ToString() : L.T("key.hexPrefix") + key.ToString("X2");
            }
        }
        internal static int[] CommonKeys()
        {
            var keys = new List<int> { 32,13,27,9,8,37,38,39,40,33,34,35,36,45,46 };
            keys.AddRange(Enumerable.Range(65,26)); keys.AddRange(Enumerable.Range(48,10)); keys.AddRange(Enumerable.Range(112,24));
            keys.AddRange(Enumerable.Range(96,10)); keys.AddRange(new[] {160,161,162,163,164,165,21,28,29});
            return keys.ToArray();
        }
        internal static GamepadReport GamepadOutput(ButtonBinding binding)
        {
            var output=new GamepadReport();
            if(binding.Kind!=BindingKind.Gamepad)return output;
            AddGamepad(ref output,binding.GamepadButton);
            if(binding.AdditionalButtons!=null)
                foreach(string target in binding.AdditionalButtons)AddGamepad(ref output,target);
            return output;
        }
        private static void AddGamepad(ref GamepadReport report, string target)
        {
            int index = Array.IndexOf(PadTargets, target);
            if (index < 0) throw new InvalidDataException(L.T("error.buttonTarget"));
            if (target == "LT") report.LeftTrigger = 255;
            else if (target == "RT") report.RightTrigger = 255;
            else report.Buttons |= PadMasks[index];
        }
    }

    internal interface IKeyboardSender
    {
        bool IsDown(ushort key);
        void Down(ushort key);
        void Up(ushort key);
    }

    internal sealed class WindowsKeyboardSender : IKeyboardSender
    {
        [StructLayout(LayoutKind.Sequential)] internal struct KeyboardInput
        { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Explicit, Size=32)] internal struct InputData
        { [FieldOffset(0)] public KeyboardInput Keyboard; }
        [StructLayout(LayoutKind.Sequential)] internal struct Input
        { public uint Type; public InputData Data; }
        [DllImport("user32.dll", SetLastError=true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint key, uint mapping);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        public bool IsDown(ushort key) { return GetAsyncKeyState(key) < 0; }
        internal static Input MakeInput(ushort key, bool release)
        { return MakeInputFromScan(key,release,MapVirtualKeyW(key,4)); }
        internal static Input MakeInputFromScan(ushort key, bool release, uint scan)
        {
            bool useScan = scan != 0 && (scan & 0xff00) != 0xe100;
            bool extended = (scan & 0xff00) == 0xe000 || (scan == 0 && ((key >= 33 && key <= 40) || key == 45 || key == 46 || key == 111 || key == 163 || key == 165));
            var keyboard = new KeyboardInput {
                VirtualKey = useScan ? (ushort)0 : key,
                Scan = useScan ? (ushort)(scan & 0xff) : (ushort)0,
                Flags = (release ? 2u : 0u) | (useScan ? 8u : 0u) | (extended ? 1u : 0u),
                Extra = new UIntPtr(0x53325849)
            };
            return new Input { Type = 1, Data = new InputData { Keyboard = keyboard } };
        }
        private static void Send(ushort key, bool release)
        {
            AppPrivileges.CheckKeyboardPermission();
            if (SendInput(1, new[] { MakeInput(key,release) }, Marshal.SizeOf(typeof(Input))) != 1)
                throw new IOException(L.T("error.keyboardSend"));
        }
        public void Down(ushort key) { Send(key,false); }
        public void Up(ushort key) { Send(key,true); }
    }

    internal sealed class KeyboardState
    {
        private readonly IKeyboardSender sender;
        private readonly HashSet<ushort> owned = new HashSet<ushort>();
        internal KeyboardState(IKeyboardSender output) { sender = output; }
        internal bool HasHeldKeys { get { return owned.Count > 0; } }
        private static int Priority(ushort key)
        { return BindingCatalog.Modifier(key) ? key : 1000 + key; }
        internal void Apply(HashSet<ushort> desired)
        {
            ReleaseUndesired(desired);
            if (desired.Count == 0) return;
            foreach (ushort key in desired.OrderBy(Priority))
                if (!owned.Contains(key) && !sender.IsDown(key))
                { sender.Down(key); owned.Add(key); }
        }
        private void ReleaseUndesired(HashSet<ushort> desired)
        {
            if (owned.Count == 0) return;
            Exception first = null;
            foreach (ushort key in owned.Where(k => !desired.Contains(k)).OrderByDescending(Priority).ToArray())
            {
                try { sender.Up(key); owned.Remove(key); }
                catch (Exception error) { if (first == null) first = error; }
            }
            if (first != null) throw new IOException(L.T("error.keyRelease"), first);
        }
        internal void ReleaseAll() { ReleaseUndesired(new HashSet<ushort>()); }
    }

    internal sealed class BackButtonMapper
    {
        private readonly ControllerMapping settings;
        private readonly GamepadReport glOutput,grOutput;
        private readonly KeyboardState keyboard;
        private readonly HashSet<ushort> desired = new HashSet<ushort>();
        private bool initialized;
        private byte blocked;
        internal BackButtonMapper(ControllerMapping options, KeyboardState state, byte? previouslyHeld=null)
        {
            settings=options; keyboard=state;
            glOutput=BindingCatalog.GamepadOutput(options.GlBinding);
            grOutput=BindingCatalog.GamepadOutput(options.GrBinding);
            initialized=previouslyHeld.HasValue; blocked=previouslyHeld.GetValueOrDefault();
        }
        internal static byte PhysicalButtons(byte[] packet) { return (byte)(packet[8] & 3); }
        internal void Apply(byte[] packet, ref GamepadReport report)
        {
            byte physical = PhysicalButtons(packet);
            if (!initialized) { blocked = physical; initialized = true; }
            blocked &= physical;
            byte active = (byte)(physical & ~blocked);
            desired.Clear();
            if ((active & 1) != 0) Bind(settings.GrBinding,grOutput,ref report);
            if ((active & 2) != 0) Bind(settings.GlBinding,glOutput,ref report);
            keyboard.Apply(desired);
        }
        private void Bind(ButtonBinding binding,GamepadReport output,ref GamepadReport report)
        {
            if (binding.Kind == BindingKind.Gamepad)
            {
                // Each report starts with the physical controls. Merge all held
                // sources before the one XInput update, including shared targets.
                report.Buttons |= output.Buttons;
                report.LeftTrigger |= output.LeftTrigger;
                report.RightTrigger |= output.RightTrigger;
            }
            else if (binding.Kind == BindingKind.Keyboard)
            {
                if ((binding.Modifiers & 1) != 0) desired.Add(162);
                if ((binding.Modifiers & 2) != 0) desired.Add(160);
                if ((binding.Modifiers & 4) != 0) desired.Add(164);
                desired.Add((ushort)binding.KeyCode);
            }
        }
        internal void ReleaseAll() { keyboard.ReleaseAll(); }
    }
}
