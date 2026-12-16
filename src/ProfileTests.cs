using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Threading;

namespace Switch2XInput
{
    internal static partial class Tests
    {
        private const string GamePath=@"C:\Games\Example.exe";
        private static ButtonSwap Swap(string a,string b){return new ButtonSwap{First=a,Second=b};}
        // Opt-in integration check. No keyboard events are sent to the active app.
        private static void CheckForeground()
        {
            var window=new ForegroundApp();
            string path=window.Current(0);
            Check(!string.IsNullOrEmpty(path),"An accessible foreground window is required.");
            var s=new AppSettings();
            var profile=s.ForApplication(path);
            profile.GlBinding=Key(112,1);profile.GrBinding=Pad("RT");profile.Swaps.Add(Swap("A","L"));
            s.Profiles.Add(profile);
            var keys=new FakeKeyboard();
            var r=new ProfileRouter(s,new KeyboardState(keys));
            r.Select(window.Current(10));r.Map(Back(0),new GamepadReport());
            var report=r.Map(Back(3),new GamepadReport{Buttons=0x1000});
            Check(r.Active==profile && report.Buttons==0x100 && report.RightTrigger==255 && keys.Held.Contains(112),"Foreground mapping");
            r.Select(null);
            Check(r.Active==s && keys.Held.Count==0,"Fallback");
            Console.WriteLine("PASS Windows foreground profile, simulated GL/GR and swap, default fallback");
        }
        private static void ProfileTests()
        {
            Test("Existing settings without profiles retain GL, GR, layout and startup flags",delegate{
                WithLanguages(delegate(string directory){
                    string file=Path.Combine(directory,"settings.json");
                    File.WriteAllText(file,@"{""Language"":""ja-JP"",""MatchLabels"":true,""DeadzonePercent"":12,""StartupInTray"":false,""GlBinding"":{""Kind"":"+((int)BindingKind.Keyboard)+@",""KeyCode"":112,""Modifiers"":1},""GrBinding"":{""Kind"":"+((int)BindingKind.Keyboard)+@",""KeyCode"":113,""Modifiers"":1}}");
                    bool detected;
                    var s=SettingsStore.Load(file,CultureInfo.InvariantCulture,out detected);
                    Check(!detected && !s.StartupInTray && s.MatchLabels && s.DeadzonePercent==12 && s.Profiles.Count==0 && s.Swaps.Count==0,"Legacy defaults");
                    Check(s.GlBinding.KeyCode==112 && s.GrBinding.KeyCode==113 && s.GlBinding.Modifiers==1,"Legacy bindings");
                });
            });
            Test("Independent profiles persist including custom swaps and Unicode executable names",delegate{
                WithLanguages(delegate(string directory){
                    string file=Path.Combine(directory,"settings.json");
                    var s=new AppSettings{GlBinding=Key(112,1),GrBinding=Pad("RT")};
                    s.Swaps.Add(Swap("L","ZL"));
                    var p=s.ForApplication(@"C:\ゲーム\Example.exe");
                    p.GlBinding.KeyCode=115;p.Swaps[0].First="R";p.DeadzonePercent=22;
                    s.Profiles.Add(p);
                    var copy=s.Copy();copy.Profiles[0].GrBinding=Key(66); copy.Profiles[0].Swaps[0].Second="ZR";
                    SettingsStore.Save(s,file);
                    bool detected;
                    var saved=SettingsStore.Load(file,CultureInfo.InvariantCulture,out detected);
                    var app=saved.Profiles[0];
                    Check(saved.GlBinding.KeyCode==112 && saved.Swaps[0].First=="L" && saved.DeadzonePercent==8,"Original was modified");
                    Check(app.Executable==p.Executable && app.GlBinding.KeyCode==115 && app.GrBinding.GamepadButton=="RT" &&
                        app.DeadzonePercent==22 && app.Swaps[0].First=="R" && app.Swaps[0].Second=="ZL","Profile data");
                });
            });
            Test("Reject ambiguous profiles, invalid paths, overlapping and unknown buttons",delegate{
                var s=new AppSettings();
                s.Profiles.Add(s.ForApplication(GamePath));s.Profiles.Add(s.ForApplication(@"C:\GAMES\.\example.exe"));
                Throws<InvalidDataException>(s.Validate);
                s.Profiles.RemoveAt(1);
                foreach(string path in new[]{null,"Example.exe",@"C:\Games\Example.bat"}){
                    s.Profiles[0].Executable=path;Throws<InvalidDataException>(s.Validate);
                }
                s.Profiles[0].Executable=GamePath;
                var swaps=s.Profiles[0].Swaps;
                swaps.Add(Swap("A","B"));
                foreach(string name in new[]{"A","B","Y","invalid",null}){
                    swaps.Add(Swap("Y",name));Throws<InvalidDataException>(s.Validate);swaps.RemoveAt(1);
                }
            });
            Test("Native executable lookup resolves this process and fails safely for PID zero",delegate{
                using(var me=Process.GetCurrentProcess())
                    Check(string.Equals(me.MainModule.FileName,ForegroundApp.ReadPath((uint)me.Id),StringComparison.OrdinalIgnoreCase),"Native path");
                Check(ForegroundApp.ReadPath(0)==null,"PID zero");
            });
            Test("Routing uses the full path, ignores case and falls back to common settings",delegate{
                var s=new AppSettings();s.Profiles.Add(s.ForApplication(GamePath));s.Profiles.Add(s.ForApplication(@"D:\Games\Example.exe"));
                var r=new ProfileRouter(s,new KeyboardState(new FakeKeyboard()));
                r.Select(GamePath.ToUpperInvariant());Check(r.Active==s.Profiles[0],"Case-insensitive match");
                r.Select(@"d:\games\example.exe");Check(r.Active==s.Profiles[1],"Second path");
                r.Select(@"D:\Example.exe");Check(r.Active==s,"Same name, different directory");
                r.Select(GamePath);r.Select(null);Check(r.Active==s,"Missing foreground");
            });
            Test("Focus changes release shared keyboard chords and block held inputs until release",delegate{
                var s=new AppSettings{GlBinding=Key(112,1),GrBinding=Key(113,1)};
                var p=s.ForApplication(GamePath);p.GlBinding=Pad("RT");p.GrBinding=Key(65);s.Profiles.Add(p);
                var keys=new FakeKeyboard();var r=new ProfileRouter(s,new KeyboardState(keys));
                var none=new GamepadReport();var held=new GamepadReport{Buttons=0x1000,LeftTrigger=255};
                r.Select(null);r.Map(Back(0),none);r.Map(Back(3),held);
                r.Select(@"C:\Other.exe");Check(keys.Held.Count==3,"Unrelated window reset common settings");
                r.Select(GamePath);Check(keys.Held.Count==0 && keys.Events.Count==6,"Release shared modifier");
                Check(Neutral(r.Map(Back(3),held)) && keys.Held.Count==0,"Held inputs leaked");
                r.Map(Back(0),none);
                Check(r.Map(Back(3),held).RightTrigger==255 && keys.Held.Contains(65),"Rearm");
                r.Select(null);Check(keys.Held.Count==0,"Fallback key release");
            });
            Test("A fresh back press on the first report after a focus change is accepted",delegate{
                var s=new AppSettings();var p=s.ForApplication(GamePath);p.GlBinding=Pad("A");s.Profiles.Add(p);
                var r=new ProfileRouter(s,new KeyboardState(new FakeKeyboard()));r.Select(null);r.Map(Back(0),new GamepadReport());
                r.Select(GamePath);Check(r.Map(Back(2),new GamepadReport()).Buttons==0x1000,"New press lost");
            });
            Test("Swaps handle triggers, d-pad, both held and physical layout before direct GL targets",delegate{
                var s=new AppSettings{GlBinding=Pad("A")};
                s.Swaps.Add(Swap("L","ZL"));s.Swaps.Add(Swap("↑","ZR"));s.Swaps.Add(Swap("A","X"));
                var r=new ProfileRouter(s,new KeyboardState(new FakeKeyboard()));r.Select(null);
                var value=r.Map(Back(0),new GamepadReport{Buttons=0x1101});
                Check(value.LeftTrigger==255 && value.RightTrigger==255 && value.Buttons==0x8000,"Swaps before position layout");
                value=r.Map(Back(2),new GamepadReport{LeftTrigger=255,RightTrigger=255});
                Check(value.Buttons==0x1101 && value.LeftTrigger==0 && value.RightTrigger==0,"Reverse and GL");
                value=r.Map(Back(0),new GamepadReport{Buttons=0x101,LeftTrigger=255,RightTrigger=255});
                Check(value.Buttons==0x101 && value.LeftTrigger==255 && value.RightTrigger==255,"Simultaneous swap");
            });
            Test("Every physical swap selector matches its USB button in both directions",delegate{
                var names=new[]{"A","B","X","Y","L","R","ZL","ZR","−","+","LS","RS","↑","↓","←","→","Home"};
                var bytes=new[]{5,5,5,5,7,5,7,5,6,6,6,6,7,7,7,7,6};
                var masks=new byte[]{8,4,2,1,64,64,128,128,1,2,8,4,2,1,8,4,16};
                for(int i=0;i<names.Length;i++){
                    int j=(i+1)%names.Length;
                    var s=new AppSettings{MatchLabels=true};s.Swaps.Add(Swap(names[i],names[j]));
                    var r=new ProfileRouter(s,new KeyboardState(new FakeKeyboard()));r.Select(null);
                    var a=Packet();a[bytes[i]]=masks[i];
                    var b=Packet();b[bytes[j]]=masks[j];
                    var first=Decode(a,true,8);var second=Decode(b,true,8);
                    Check(r.Map(a,first).Equals(second) && r.Map(b,second).Equals(first),"Pair "+names[i]+" and "+names[j]);
                }
            });
            Test("One connected session switches layout and deadzone while keeping preview physical",delegate{
                var s=new AppSettings();var p=s.ForApplication(GamePath);p.MatchLabels=true;p.DeadzonePercent=40;p.Swaps.Add(Swap("A","Y"));s.Profiles.Add(p);
                var output=new FakeOutput();
                using(var cancel=new CancellationTokenSource()){
                    var input=new ScriptedInput{Cancel=cancel,End="cancel"};
                    var a=Packet();a[5]=8;Array.Copy(Pair(2450,2048),0,a,11,3);
                    foreach(var packet in new[]{a,Packet(),a,Packet(),a})input.Frames.Enqueue(packet);
                    try{
                        SessionLoop.Run(input,output,s,cancel.Token,delegate(GamepadReport value,byte back,GamepadReport raw,string path){
                            bool active=input.Now>=150 && input.Now<=200;
                            Check(path==(active?GamePath:null) && output.Detaches==0,"Session profile");
                            if(input.Now%100==50)Check(raw.Buttons==0x1000 && value.Buttons==(active?0x8000:0x2000) && (value.LeftX==0)==active,"Physical preview or mapping");
                        },()=>input.Now,new KeyboardState(new FakeKeyboard()),ms=>ms>=150 && ms<=200 ? GamePath : null);
                    }catch(OperationCanceledException){}
                    Check(output.Updates==5 && output.Detaches==1,"Controller detached on transition");
                }
            });
        }
    }
}
