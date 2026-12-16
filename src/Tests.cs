using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace Switch2XInput
{
    internal static partial class Tests
    {
        private static int passed;
        private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        private static void Test(string name, Action body) { body(); passed++; Console.WriteLine("PASS " + name); }
        private static byte[] Pair(int x, int y) { return new[] { (byte)x, (byte)((x >> 8) | ((y & 15) << 4)), (byte)(y >> 4) }; }
        private static byte[] Packet()
        { var data = new byte[64]; data[0] = 5; Array.Copy(Pair(2048,2048),0,data,11,3); Array.Copy(Pair(2048,2048),0,data,14,3); return data; }
        private static GamepadReport Decode(byte[] data, bool labels, int zone)
        { GamepadReport r; Check(Protocol.TryDecode(data, Protocol.DefaultCalibration(), labels, zone, out r), "Decode failed"); return r; }
        private static bool Neutral(GamepadReport r)
        { return r.Buttons == 0 && r.LeftTrigger == 0 && r.RightTrigger == 0 && r.LeftX == 0 && r.LeftY == 0 && r.RightX == 0 && r.RightY == 0; }
        internal static AxisCalibration[] Factory()
        { return new[] { new AxisCalibration(1997,1583,1584), new AxisCalibration(2189,1512,1591), new AxisCalibration(2177,1552,1586), new AxisCalibration(2130,1525,1633) }; }
        private sealed class FakeInput : IInputDevice
        {
            internal long Now;
            internal int Reads;
            internal CancellationTokenSource Cancel;
            internal bool Malformed;
            public AxisCalibration[] Calibration { get { return Protocol.DefaultCalibration(); } }
            public string CalibrationSource { get { return "test"; } }
            public byte[] Read(uint timeout)
            {
                Now += 50; Reads++;
                if (Reads == 1) { var p = Packet(); p[5] = 4; return p; }
                if (Cancel != null) Cancel.Cancel();
                return Malformed ? new byte[64] : null;
            }
            public void Dispose() { }
        }
        private sealed class FakeOutput : IXboxOutput
        {
            internal int Updates, Detaches;
            internal GamepadReport Last;
            public void Attach() { }
            public void Update(GamepadReport report) { Updates++; Last = report; }
            public void Detach() { Detaches++; }
            public void Dispose() { }
        }
        private sealed class FakeKeyboard : IKeyboardSender
        {
            internal readonly List<string> Events = new List<string>();
            internal readonly HashSet<ushort> Held = new HashSet<ushort>();
            internal ushort FailUp;
            public bool IsDown(ushort key) { return Held.Contains(key); }
            public void Down(ushort key) { Held.Add(key); Events.Add("D"+key); }
            public void Up(ushort key) { if(key==FailUp)throw new IOException("test failure");Held.Remove(key);Events.Add("U"+key); }
        }
        private sealed class ScriptedInput : IInputDevice
        {
            internal readonly Queue<byte[]> Frames = new Queue<byte[]>();
            internal long Now;
            internal string End = "stale";
            internal CancellationTokenSource Cancel;
            public AxisCalibration[] Calibration { get { return Protocol.DefaultCalibration(); } }
            public string CalibrationSource { get { return "test"; } }
            public byte[] Read(uint timeout)
            {
                Now+=50;
                if(Frames.Count>0)return Frames.Dequeue();
                if(End=="disconnect")throw new IOException("disconnected");
                if(End=="cancel")Cancel.Cancel();
                return null;
            }
            public void Dispose() { }
        }
        private static ButtonBinding Key(int code,int modifiers=0)
        { return new ButtonBinding{Kind=BindingKind.Keyboard,KeyCode=code,Modifiers=modifiers}; }
        private static ButtonBinding Pad(string button)
        { return new ButtonBinding{Kind=BindingKind.Gamepad,GamepadButton=button}; }
        private static ButtonBinding MultiPad(string first,params string[] additional)
        { return new ButtonBinding{Kind=BindingKind.Gamepad,GamepadButton=first,AdditionalButtons=additional}; }
        private static byte[] Back(byte bits)
        { var packet=Packet();packet[8]=bits;return packet; }
        private static GamepadReport Map(BackButtonMapper mapper,byte bits,byte physicalFace=0)
        { var packet=Back(bits);packet[5]=physicalFace;var report=Decode(packet,true,8);mapper.Apply(packet,ref report);return report; }
        private static void MultiButtonTests()
        {
            Test("Multiple gamepad targets press, hold and release in the same report",delegate{
                var s=new AppSettings{GlBinding=MultiPad("LB","X","RT"),GrBinding=MultiPad("RB","↑","LT","Home")};
                var keys=new FakeKeyboard();var mapper=new BackButtonMapper(s,new KeyboardState(keys));
                Check(Neutral(Map(mapper,3)),"Held on startup");Map(mapper,0);
                for(int i=0;i<12;i++){
                    var gl=Map(mapper,2);
                    Check(gl.Buttons==0x4100 && gl.LeftTrigger==0 && gl.RightTrigger==255,"Incomplete GL");
                }
                var both=Map(mapper,3);
                Check(both.Buttons==0x4701 && both.LeftTrigger==255 && both.RightTrigger==255,"Incomplete union");
                var gr=Map(mapper,1);
                Check(gr.Buttons==0x601 && gr.LeftTrigger==255 && gr.RightTrigger==0,"GR release independence");
                Check(Neutral(Map(mapper,0)) && keys.Events.Count==0,"Release or unintended keyboard output");
            });
            Test("Shared button and trigger stay down until all physical and back sources release",delegate{
                var s=new AppSettings{GlBinding=MultiPad("A","LT","LS"),GrBinding=MultiPad("A","LT","RS")};
                var mapper=new BackButtonMapper(s,new KeyboardState(new FakeKeyboard()));Map(mapper,0);
                foreach(byte bits in new byte[]{3,1,3,2}){
                    var held=Map(mapper,bits);
                    int expected=0x1000|((bits&1)==1?0x80:0)|((bits&2)==2?0x40:0);
                    Check(held.Buttons==expected && held.LeftTrigger==255,"Shared target released early");
                }
                var physical=Packet();physical[5]=8;physical[7]=128;
                var report=Decode(physical,true,8);mapper.Apply(physical,ref report);
                Check(report.Buttons==0x1000 && report.LeftTrigger==255 && Neutral(Map(mapper,0)),"Physical hold lost");
            });
            Test("A shortcut on one side can coexist with multiple gamepad targets on the other",delegate{
                var keys=new FakeKeyboard();
                var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(112,1),GrBinding=MultiPad("Back","Start","RT")},new KeyboardState(keys));
                Map(mapper,0);var both=Map(mapper,3);
                Check(both.Buttons==0x30 && both.RightTrigger==255 && keys.Held.Count==2,"Mixed press");
                Check(Map(mapper,1).Buttons==0x30 && keys.Held.Count==0,"Keyboard release");
                Check(Neutral(Map(mapper,0)) && string.Join(",",keys.Events)=="D162,D112,U112,U162","Shortcut altered");
            });
            Test("Multi-button assignments persist per profile and copies own their arrays",delegate{
                WithLanguages(delegate(string directory){
                    string file=Path.Combine(directory,"buttons.json");
                    var s=new AppSettings{GlBinding=MultiPad("RT","LB","A"),GrBinding=Pad("B")};
                    var p=s.ForApplication(GamePath);p.GlBinding.AdditionalButtons[0]="RB";p.GrBinding=MultiPad("↓","←","LT");
                    s.Profiles.Add(p);
                    var copy=s.Copy();copy.GlBinding.AdditionalButtons[1]="X";copy.Profiles[0].GrBinding.AdditionalButtons[0]="→";
                    SettingsStore.Save(s,file);bool detected;
                    var saved=SettingsStore.Load(file,System.Globalization.CultureInfo.InvariantCulture,out detected);
                    Check(saved.GlBinding.GamepadButton=="RT" && string.Join(",",saved.GlBinding.AdditionalButtons)=="LB,A","Default independent array");
                    Check(saved.GrBinding.GamepadButton=="B" && saved.GrBinding.AdditionalButtons==null,"Single mapping changed");
                    var app=saved.Profiles[0];
                    Check(app.GlBinding.AdditionalButtons[0]=="RB" && string.Join(",",app.GrBinding.AdditionalButtons)=="←,LT","Profile array lost");
                    saved.Profiles.Clear();saved.GlBinding=Key(112,1);SettingsStore.Save(saved,file);
                    Check(!File.ReadAllText(file).Contains("AdditionalButtons"),"Unnecessary data in legacy bindings");
                });
            });
            Test("Invalid extra targets, duplicates and non-gamepad combinations are rejected",delegate{
                foreach(var b in new[]{MultiPad("A","A"),MultiPad("A","RT","RT"),MultiPad("B",""),MultiPad("X","bad"),
                    MultiPad("A","Y",null),new ButtonBinding{Kind=BindingKind.Keyboard,AdditionalButtons=new[]{"A"}}})
                    Throws<InvalidDataException>(b.Validate);
            });
            Test("Profile transition suppresses held combos and new combos bypass face layout and swaps",delegate{
                var s=new AppSettings{GlBinding=MultiPad("A","B")};
                var p=s.ForApplication(GamePath);p.GlBinding=MultiPad("X","LT","Start");p.Swaps.Add(Swap("X","R"));s.Profiles.Add(p);
                var r=new ProfileRouter(s,new KeyboardState(new FakeKeyboard()));var none=new GamepadReport();
                r.Select(null);r.Map(Back(0),none);
                Check(r.Map(Back(2),none).Buttons==0x3000,"Common combination");
                r.Select(GamePath);Check(Neutral(r.Map(Back(2),none)),"Held shortcut leaked to app");
                r.Map(Back(0),none);var app=r.Map(Back(2),none);
                Check(app.Buttons==0x4010 && app.LeftTrigger==255,"Wrong app combination");
                r.Select(null);Check(Neutral(r.Map(Back(2),none)),"Held shortcut leaked to default");
            });
            Test("All Xbox targets combine in one update and the next release is neutral",delegate{
                var targets=BindingCatalog.PadTargets;
                var extras=new string[targets.Length-1];Array.Copy(targets,1,extras,0,extras.Length);
                var s=new AppSettings{GrBinding=MultiPad(targets[0],extras)};
                using(var cancel=new CancellationTokenSource()){
                    var input=new ScriptedInput{Cancel=cancel,End="cancel"};var output=new FakeOutput();
                    input.Frames.Enqueue(Back(0));input.Frames.Enqueue(Back(1));input.Frames.Enqueue(Back(0));
                    try{
                        SessionLoop.Run(input,output,s,cancel.Token,delegate(GamepadReport value,byte bits,GamepadReport raw,string path){
                            Check(Neutral(raw) && output.Last.Equals(value),"Unexpected preview or output");
                            if(bits==1)Check(value.Buttons==0xf7ff && value.LeftTrigger==255 && value.RightTrigger==255,"Missing target");
                            else Check(Neutral(value),"Non-neutral report");
                        },()=>input.Now,new KeyboardState(new FakeKeyboard()));
                    }catch(OperationCanceledException){}
                    Check(output.Updates==3 && output.Detaches==1,"Extra or absent XInput updates");
                }
            });
        }
        private static void RemappingTests()
        {
            MultiButtonTests();
            Test("SendInput x64 ABI and extended scan codes",delegate
            {
                Check(Marshal.SizeOf(typeof(WindowsKeyboardSender.KeyboardInput))==24&&Marshal.SizeOf(typeof(WindowsKeyboardSender.Input))==40,"INPUT layout");
                var up=WindowsKeyboardSender.MakeInputFromScan(38,true,0xe048);Check(up.Type==1&&(up.Data.Keyboard.Flags&11)==11&&up.Data.Keyboard.Scan==0x48,"Arrow scan code");
                var space=WindowsKeyboardSender.MakeInputFromScan(32,false,0x39);Check(space.Data.Keyboard.Flags==8&&space.Data.Keyboard.VirtualKey==0,"Space scan code");
                var fallback=WindowsKeyboardSender.MakeInputFromScan(38,true,0);Check(fallback.Data.Keyboard.VirtualKey==38&&fallback.Data.Keyboard.Flags==3,"Virtual key fallback");
            });
            Test("legacy settings migrate to unmapped back buttons",delegate
            {
                using(var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"MatchLabels\":true,\"DeadzonePercent\":8,\"StartConversionOnLaunch\":true}"))){
                    var s=(AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(stream);s.Validate();
                    Check(s.MatchLabels&&s.GlBinding.Kind==BindingKind.None&&s.GrBinding.Kind==BindingKind.None,"Settings migration");}
            });
            Test("back-button settings persist and copy independently",delegate
            {
                var s=new AppSettings{GlBinding=Key(65,3),GrBinding=Pad("RT")};
                using(var stream=new MemoryStream()){
                    var serializer=new DataContractJsonSerializer(typeof(AppSettings));serializer.WriteObject(stream,s);stream.Position=0;
                    var loaded=(AppSettings)serializer.ReadObject(stream);loaded.Validate();
                    Check(loaded.GlBinding.KeyCode==65&&loaded.GlBinding.Modifiers==3&&loaded.GrBinding.GamepadButton=="RT","Binding serialization");
                    var copy=loaded.Copy();copy.GlBinding.KeyCode=66;Check(loaded.GlBinding.KeyCode==65,"Binding copy alias");}
            });
            Test("reject malformed back-button mappings",delegate
            {
                foreach(var binding in new[]{Key(0),Key(91),Key(300),Key(65,8),Pad("invalid"),new ButtonBinding{Kind=(BindingKind)99}}){
                    bool failed=false;try{binding.Validate();}catch(InvalidDataException){failed=true;}Check(failed,"Bad mapping accepted");}
            });
            Test("GR and GL are independent physical bits",delegate
            {
                var keyboard=new FakeKeyboard();var mapper=new BackButtonMapper(new AppSettings{GlBinding=Pad("X"),GrBinding=Pad("B")},new KeyboardState(keyboard));
                Map(mapper,0);Check(Map(mapper,1).Buttons==0x2000,"GR bit");Check(Map(mapper,2).Buttons==0x4000,"GL bit");Check(Map(mapper,3).Buttons==0x6000,"Both bits");
            });
            Test("mapped gamepad button preserves physical hold",delegate
            {
                var mapper=new BackButtonMapper(new AppSettings{GrBinding=Pad("A")},new KeyboardState(new FakeKeyboard()));Map(mapper,0);
                Check(Map(mapper,1,8).Buttons==0x1000&&Map(mapper,0,8).Buttons==0x1000&&Map(mapper,0).Buttons==0,"Physical overlap");
            });
            Test("back buttons can map to both triggers",delegate
            {
                var mapper=new BackButtonMapper(new AppSettings{GlBinding=Pad("LT"),GrBinding=Pad("RT")},new KeyboardState(new FakeKeyboard()));Map(mapper,0);
                var both=Map(mapper,3);Check(both.LeftTrigger==255&&both.RightTrigger==255,"Trigger mapping");Check(Neutral(Map(mapper,0)),"Trigger release");
            });
            Test("keyboard holds send one down and one up",delegate
            {
                var keyboard=new FakeKeyboard();var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(65)},new KeyboardState(keyboard));Map(mapper,0);
                for(int i=0;i<20;i++)Map(mapper,2);Map(mapper,0);Check(string.Join(",",keyboard.Events)=="D65,U65","Key repeat or missed release");
            });
            Test("same key on GL and GR stays held until both released",delegate
            {
                var keyboard=new FakeKeyboard();var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(65),GrBinding=Key(65)},new KeyboardState(keyboard));Map(mapper,0);
                Map(mapper,1);Map(mapper,3);Map(mapper,2);Check(string.Join(",",keyboard.Events)=="D65","Early key release");Map(mapper,0);Check(string.Join(",",keyboard.Events)=="D65,U65","Shared key cleanup");
            });
            Test("shared chord modifiers and key release ordering",delegate
            {
                var keyboard=new FakeKeyboard();var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(65,1),GrBinding=Key(66,1)},new KeyboardState(keyboard));Map(mapper,0);
                Map(mapper,2);Map(mapper,3);Map(mapper,1);Map(mapper,0);
                Check(string.Join(",",keyboard.Events)=="D162,D65,D66,U65,U66,U162","Chord ownership");
            });
            Test("held buttons at session start require release before mapping",delegate
            {
                var keyboard=new FakeKeyboard();var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(65)},new KeyboardState(keyboard));Map(mapper,2);Map(mapper,2);
                Check(keyboard.Events.Count==0,"Startup held key injected");Map(mapper,0);Map(mapper,2);mapper.ReleaseAll();Check(string.Join(",",keyboard.Events)=="D65,U65","Startup arming");
            });
            Test("preexisting physical key is not released by mapper",delegate
            {
                var keyboard=new FakeKeyboard();keyboard.Held.Add(65);var mapper=new BackButtonMapper(new AppSettings{GlBinding=Key(65)},new KeyboardState(keyboard));Map(mapper,0);Map(mapper,2);Map(mapper,0);
                Check(keyboard.Events.Count==0&&keyboard.Held.Contains(65),"Physical key stolen");
            });
            Test("failed key-up releases other keys and retains pending key",delegate
            {
                var keyboard=new FakeKeyboard();var state=new KeyboardState(keyboard);state.Apply(new HashSet<ushort>{65,66});keyboard.FailUp=65;
                bool failed=false;try{state.ReleaseAll();}catch(IOException){failed=true;}
                Check(failed&&state.HasHeldKeys&&keyboard.Held.Contains(65)&&!keyboard.Held.Contains(66),"Partial cleanup lost ownership");
                keyboard.FailUp=0;state.ReleaseAll();Check(!state.HasHeldKeys&&keyboard.Held.Count==0,"Pending cleanup retry");
            });
            Test("disconnect, stale input and cancellation release mapped keys",delegate
            {
                foreach(string mode in new[]{"disconnect","stale","cancel"})using(var cancel=new CancellationTokenSource()){
                    var input=new ScriptedInput{End=mode,Cancel=cancel};input.Frames.Enqueue(Back(0));input.Frames.Enqueue(Back(2));
                    var keyboard=new FakeKeyboard();var output=new FakeOutput();bool ended=false;
                    try{SessionLoop.Run(input,output,new AppSettings{GlBinding=Key(65)},cancel.Token,delegate{},delegate{return input.Now;},new KeyboardState(keyboard));}
                    catch(IOException){ended=true;}catch(OperationCanceledException){ended=true;}
                    Check(ended&&string.Join(",",keyboard.Events)=="D65,U65"&&output.Detaches==1,"Session cleanup: "+mode);}
            });
            Test("NumLock toggle sends a complete key press only when needed",delegate
            {
                var keyboard=new FakeKeyboard();AppPrivileges.SetNumLock(true,true,keyboard);Check(keyboard.Events.Count==0,"Unneeded NumLock toggle");
                AppPrivileges.SetNumLock(true,false,keyboard);Check(string.Join(",",keyboard.Events)=="D144,U144"&&keyboard.Held.Count==0,"NumLock on");
                AppPrivileges.SetNumLock(false,true,keyboard);Check(string.Join(",",keyboard.Events)=="D144,U144,D144,U144","NumLock off");
            });
            Test("NumLock does not interfere with a physically held key",delegate
            {
                var keyboard=new FakeKeyboard();keyboard.Held.Add(144);bool failed=false;
                try{AppPrivileges.SetNumLock(true,false,keyboard);}catch(IOException){failed=true;}
                Check(failed&&keyboard.Events.Count==0&&keyboard.Held.Contains(144),"Held NumLock key");
            });
            Test("restart waits for the previous single-instance owner",delegate
            {
                string name=@"Local\Switch2XInput.Tests."+Guid.NewGuid().ToString("N");
                using(var ready=new ManualResetEvent(false))using(var release=new ManualResetEvent(false)){
                    var thread=new Thread(delegate(){using(var first=new InstanceGate(name)){Check(first.Enter(0),"First owner");ready.Set();release.WaitOne();}});
                    thread.Start();Check(ready.WaitOne(3000),"Mutex setup");
                    using(var second=new InstanceGate(name)){
                        try{Check(!second.Enter(0),"Second instance entered too early");}finally{release.Set();}
                        Check(second.Enter(3000),"Restart did not acquire released mutex");}
                    Check(thread.Join(3000),"Previous owner thread did not exit");}
            });
        }
        private static void RunTests()
        {
            Test("x64 native structure layouts", delegate
            {
                Check(IntPtr.Size == 8 && Marshal.SizeOf(typeof(GamepadReport)) == 12, "Report layout");
                Check(Marshal.SizeOf(typeof(Native.InterfaceData)) == 32 && Marshal.SizeOf(typeof(Native.Overlapped)) == 32, "Windows ABI");
                Check(Marshal.SizeOf(typeof(Native.Configuration)) == 40 && Marshal.SizeOf(typeof(Native.Alternate)) == 40, "USB descriptors");
                Check(Marshal.SizeOf(typeof(Native.Endpoint)) == 32 && Marshal.SizeOf(typeof(Native.UsbInterface)) == 16, "USB endpoints");
            });
            Test("neutral packet", delegate { Check(Neutral(Decode(Packet(),false,8)), "Neutral"); });
            Test("all 15 mapped buttons including Guide", delegate
            {
                int[,] cases = { {5,1,0x4000},{5,2,0x8000},{5,4,0x1000},{5,8,0x2000},{5,64,0x200},{6,1,0x20},{6,2,0x10},{6,4,0x80},{6,8,0x40},{6,16,0x400},{7,1,2},{7,2,1},{7,4,8},{7,8,4},{7,64,0x100} };
                for (int i=0;i<cases.GetLength(0);i++) { var p=Packet(); p[cases[i,0]]=(byte)cases[i,1]; Check(Decode(p,false,8).Buttons==cases[i,2],"Button "+i); }
            });
            Test("label mapping preserves Start", delegate
            {
                int[] masks={1,2,4,8}, expected={0x8000,0x4000,0x2000,0x1000};
                for(int i=0;i<4;i++){var p=Packet();p[5]=(byte)masks[i];p[6]=2;Check(Decode(p,true,8).Buttons==(expected[i]|16),"Label mapping");}
            });
            Test("both digital trigger values", delegate
            {
                for(int left=0;left<2;left++)for(int right=0;right<2;right++){
                    var p=Packet();p[7]=(byte)(left*128);p[5]=(byte)(right*128);var r=Decode(p,false,8);
                    Check(r.LeftTrigger==left*255&&r.RightTrigger==right*255&&r.Buttons==0,"Triggers");}
            });
            Test("12-bit stick packing and Y sign", delegate
            {
                var p=Packet();Array.Copy(Pair(3072,1024),0,p,11,3);Array.Copy(Pair(1024,3072),0,p,14,3);var r=Decode(p,false,0);
                Check(r.LeftX==16392&&r.LeftY==-16384&&r.RightX==-16384&&r.RightY==16392,"Stick conversion");
            });
            Test("factory calibration center and extents", delegate
            {
                var values=new List<byte>(); values.AddRange(Pair(2000,2100));values.AddRange(Pair(1500,1600));values.AddRange(Pair(1400,1300));
                var axes=Protocol.Calibration(values.ToArray(),0);
                Check(axes[0].Convert(2000)==0&&axes[0].Convert(3500)==32767&&axes[0].Convert(600)==-32768,"X calibration");
                Check(axes[1].Convert(2100)==0&&axes[1].Convert(3700)==32767&&axes[1].Convert(800)==-32768,"Y calibration");
            });
            Test("reject invalid calibration", delegate
            {
                foreach(var data in new[]{new byte[0],new byte[9],Protocol.Hex("ff ff ff ff ff ff ff ff ff")}){
                    bool failed=false;try{Protocol.Calibration(data,0);}catch(ArgumentException){failed=true;}Check(failed,"Invalid calibration accepted");}
            });
            Test("radial deadzone and diagonal clamp", delegate
            {
                var p=Packet();Array.Copy(Pair(2100,2100),0,p,11,3);Check(Neutral(Decode(p,false,8)),"Deadzone");
                Array.Copy(Pair(4095,4095),0,p,11,3);var r=Decode(p,false,8);Check(Math.Sqrt((double)r.LeftX*r.LeftX+(double)r.LeftY*r.LeftY)<=32769,"Diagonal");
            });
            Test("extra buttons do not leak", delegate {var p=Packet();p[6]=0x60;p[8]=3;Check(Decode(p,false,8).Buttons==0,"Extra buttons");});
            Test("reject short and non-input packets", delegate
            {
                GamepadReport r;
                foreach(var p in new[]{new byte[0],new byte[63],new byte[64],Protocol.Hex("09")})
                    Check(!Protocol.TryDecode(p,Protocol.DefaultCalibration(),false,8,out r),"Invalid report");
            });
            Test("startup command length fields",delegate{foreach(var command in Protocol.InitCommands)Check(command.Length==command[5]+8,"Command size");});
            Test("stale and malformed input detach output",delegate
            {
                foreach(bool malformed in new[]{false,true}){
                    var input=new FakeInput{Malformed=malformed};var output=new FakeOutput();bool failed=false;
                    try{SessionLoop.Run(input,output,new AppSettings(),CancellationToken.None,delegate{},delegate{return input.Now;});}catch(IOException){failed=true;}
                    Check(failed&&output.Updates==1&&output.Last.Buttons==0x1000&&output.Detaches==1,"Stale input cleanup");}
            });
            Test("cancellation detaches and suppresses later input",delegate
            {
                using(var cancel=new CancellationTokenSource()){
                    var input=new FakeInput{Cancel=cancel};var output=new FakeOutput();bool stopped=false;
                    try{SessionLoop.Run(input,output,new AppSettings(),cancel.Token,delegate{},delegate{return input.Now;});}catch(OperationCanceledException){stopped=true;}
                    Check(stopped&&output.Updates==1&&output.Detaches==1,"Cancellation cleanup");}
            });
            Test("settings JSON round trip",delegate
            {
                var original=new AppSettings{MatchLabels=true,DeadzonePercent=17,StartConversionOnLaunch=false};
                var serializer=new DataContractJsonSerializer(typeof(AppSettings));
                using(var stream=new MemoryStream()){
                    serializer.WriteObject(stream,original);stream.Position=0;var result=(AppSettings)serializer.ReadObject(stream);
                    Check(result.MatchLabels&&result.DeadzonePercent==17&&!result.StartConversionOnLaunch,"Settings persistence");}
            });
            Test("invalid settings rejected",delegate
            {
                foreach(int zone in new[]{-1,51}){bool failed=false;try{new AppSettings{DeadzonePercent=zone}.Validate();}catch(InvalidDataException){failed=true;}Check(failed,"Invalid deadzone");}
            });
        }
        private static void Vectors(string source,string destination)
        {
            byte[] data=File.ReadAllBytes(source);
            if(data.Length%64!=0)throw new InvalidDataException("Vector size");
            using(var writer=new BinaryWriter(File.Create(destination)))
                for(int mode=0;mode<5;mode++)for(int offset=0;offset<data.Length;offset+=64){
                    var p=new byte[64];Array.Copy(data,offset,p,0,64);GamepadReport r;
                    bool labels=mode==2||mode==4;int zone=mode==0?0:mode==4?20:8;
                    Check(Protocol.TryDecode(p,mode<3?Protocol.DefaultCalibration():Factory(),labels,zone,out r),"Vector decode");
                    writer.Write(r.Buttons);writer.Write(r.LeftTrigger);writer.Write(r.RightTrigger);
                    writer.Write(r.LeftX);writer.Write(r.LeftY);writer.Write(r.RightX);writer.Write(r.RightY);
                }
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if(args.Length==1&&args[0]=="--startup"){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"startup-receipt.txt"),(AppPrivileges.Elevated?"elevated:":"normal:")+AppPrivileges.UserSid);return 0;}
                if(args.Length==1&&args[0]=="--windows-startup-test")return WindowsStartupIntegration();
                if(args.Length==2&&args[0]=="--steam-integration"){WindowsSteamCompatibilityTest(args[1]);return 0;}
                if(args.Length==1&&args[0]=="--steam-restart"){System.Threading.Tasks.Task.Run(delegate{SteamClient.RestartOrStart();}).GetAwaiter().GetResult();Console.WriteLine("Steam restart succeeded");return 0;}
                if(args.Length==2&&args[0]=="--ui"){UiTests.Run(args[1]);return 0;}
                if(args.Length==1&&args[0]=="--foreground-check"){CheckForeground();return 0;}
                if(args.Length==1&&args[0]=="--validate-task"){StartupRegistration.ValidateTaskDefinition();Console.WriteLine("Windows accepted startup task definition");return 0;}
                if(args.Length==3&&args[0]=="--vectors"){Vectors(args[1],args[2]);return 0;}
                LocalizationTests();RunTests();RemappingTests();ProfileTests();StartupTests();PreviewTests();SteamCompatibilityTests();Console.WriteLine(passed+" tests passed");return 0;
            }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
    }
}
