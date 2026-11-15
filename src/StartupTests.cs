using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Xml.Linq;

namespace Switch2XInput
{
    internal static partial class Tests
    {
        private sealed class FakeStartup : IStartupBackend
        {
            internal string TaskXml,Run,Fail;
            internal bool MutateFirst,CorruptTask;
            internal readonly List<string> Events=new List<string>();
            public string ReadTask(){return TaskXml;}
            public string ReadRun(){return Run;}
            private void Write(string operation,Action action)
            {
                Events.Add(operation);
                if(Fail==operation){Fail=null;if(MutateFirst)action();throw new IOException("Simulated failure");}
                action();
            }
            public void WriteTask(string xml){Write(xml==null?"task-delete":"task-write",delegate{TaskXml=CorruptTask&&xml!=null?xml.Replace("--startup","--wrong"):xml;});}
            public void WriteRun(string command){Write(command==null?"run-delete":"run-write",delegate{Run=command;});}
        }
        private static void Throws<T>(Action action) where T:Exception
        {bool failed=false;try{action();}catch(T){failed=true;}Check(failed,"Expected "+typeof(T).Name);}
        private static void StartupTests()
        {
            const string sid="S-1-5-21-1-2-3-1001",exe=@"D:\My Tools\Switch2XInputTray.exe";
            Test("Startup command quotes spaces and rejects unsafe paths",delegate{
                Check(StartupTask.Command(exe)=="\""+exe+"\" --startup","Quoted path");
                foreach(var path in new[]{"bad\"path.exe","D:relative.exe","D:\\x\n.exe"})Throws<ArgumentException>(delegate{StartupTask.Command(path);});
                Throws<ArgumentException>(delegate{StartupTask.Command("D:\\"+new string('x',260)+".exe");});
                Throws<ArgumentException>(delegate{StartupTask.Name("wrong-account");});
            });
            Test("Elevated startup is interactive, current-user only, and has no time limit",delegate{
                var xml=StartupTask.Create(exe,sid);Check(StartupTask.Matches(xml,exe,sid),"Own definition");
                Check(xml.Contains("HighestAvailable")&&xml.Contains("InteractiveToken")&&xml.Contains("PT0S"),"Task policy");
                Check(!StartupTask.Matches(xml,@"D:\Other\Switch2XInputTray.exe",sid),"Wrong path");
                Check(StartupTask.Name(sid).StartsWith("Switch2XInputTray-"),"Independent from PadOrbit");
            });
            Test("Windows account name normalization requires a matching SID",delegate{
                string xml=StartupTask.Create(exe,sid).Replace("<UserId>"+sid+"</UserId>","<UserId>PC\\TestUser</UserId>");
                Check(StartupTask.Matches(StartupTask.NormalizeAccountNames(xml,sid,delegate{return sid;}),exe,sid),"Resolved account");
                foreach(string resolved in new[]{null,"S-1-5-21-1-2-3-1002"})
                    Check(!StartupTask.IsOwned(StartupTask.NormalizeAccountNames(xml,sid,delegate{return resolved;}),sid),"Foreign account");
                string original=StartupTask.Create(exe,sid);
                Check(StartupTask.NormalizeAccountNames(original,sid,delegate{throw new Exception("Must not resolve SID");})==original,"Existing SID");
            });
            Test("Startup verification rejects extra actions, triggers, and disabled definitions",delegate{
                var ns=StartupTask.Namespace;
                foreach(string change in new[]{"extra-action","extra-trigger","disabled","wrong-working-directory","wrong-arguments"}){
                    var doc=XDocument.Parse(StartupTask.Create(exe,sid));var r=doc.Root;
                    if(change=="extra-action")r.Element(ns+"Actions").Add(new XElement(r.Element(ns+"Actions").Element(ns+"Exec")));
                    if(change=="extra-trigger")r.Element(ns+"Triggers").Add(new XElement(r.Element(ns+"Triggers").Element(ns+"LogonTrigger")));
                    if(change=="disabled")r.Element(ns+"Settings").Element(ns+"Enabled").Value="false";
                    if(change=="wrong-working-directory")r.Descendants(ns+"WorkingDirectory").First().Value=@"D:\Other";
                    if(change=="wrong-arguments")r.Descendants(ns+"Arguments").First().Value="--other";
                    Check(!StartupTask.Matches(doc.ToString(),exe,sid),change);
                }
            });
            Test("All nine startup transitions leave one registration",delegate{
                foreach(StartupMode before in Enum.GetValues(typeof(StartupMode)))foreach(StartupMode after in Enum.GetValues(typeof(StartupMode))){
                    var b=new FakeStartup{TaskXml=before==StartupMode.Administrator?StartupTask.Create(exe,sid):null,Run=before==StartupMode.Normal?StartupTask.Command(exe):null};
                    StartupTransaction.Apply(b,after,exe,sid);
                    Check((b.TaskXml!=null)==(after==StartupMode.Administrator)&&(b.Run!=null)==(after==StartupMode.Normal),"Transition");
                }
            });
            Test("Task verification precedes removal of legacy normal startup",delegate{
                var b=new FakeStartup{Run="\"D:\\Old.exe\" --background"};StartupTransaction.Apply(b,StartupMode.Administrator,exe,sid);
                Check(b.Events.IndexOf("task-write")<b.Events.IndexOf("run-delete"),"Removal order");
            });
            Test("Failed or partially applied elevated registration rolls back",delegate{
                foreach(bool partial in new[]{false,true}){
                    var b=new FakeStartup{Run="old command",Fail="task-write",MutateFirst=partial};
                    Throws<IOException>(delegate{StartupTransaction.Apply(b,StartupMode.Administrator,exe,sid);});
                    Check(b.Run=="old command"&&b.TaskXml==null,"Restore normal startup");
                }
            });
            Test("Unverified task leaves old normal startup untouched",delegate{
                var b=new FakeStartup{Run="old command",CorruptTask=true};
                Throws<IOException>(delegate{StartupTransaction.Apply(b,StartupMode.Administrator,exe,sid);});
                Check(b.Run=="old command"&&b.TaskXml==null&&!b.Events.Contains("run-delete"),"Task verification failure");
            });
            Test("Registry deletion failure restores previous startup",delegate{
                var b=new FakeStartup{Run="old command",Fail="run-delete",MutateFirst=true};
                Throws<IOException>(delegate{StartupTransaction.Apply(b,StartupMode.Administrator,exe,sid);});
                Check(b.Run=="old command"&&b.TaskXml==null,"Restore after run failure");
            });
            Test("Failed return to normal startup restores elevated task",delegate{
                string original=StartupTask.Create(exe,sid);var b=new FakeStartup{TaskXml=original,Fail="task-delete",MutateFirst=true};
                Throws<IOException>(delegate{StartupTransaction.Apply(b,StartupMode.Normal,exe,sid);});
                Check(b.TaskXml==original&&b.Run==null,"Restore admin registration");
            });
            Test("Foreign tasks and invalid modes are never mutated",delegate{
                var b=new FakeStartup{TaskXml=StartupTask.Create(exe,sid).Replace(StartupTask.Description,"Other application")};
                Throws<InvalidOperationException>(delegate{StartupTransaction.Apply(b,StartupMode.Off,exe,sid);});
                Check(b.Events.Count==0,"Foreign task writes");
                Throws<ArgumentException>(delegate{StartupTransaction.Apply(b,(StartupMode)99,exe,sid);});
            });
            Test("Different administrator account is rejected before registration",delegate{
                Throws<InvalidOperationException>(delegate{StartupRegistration.Apply(StartupMode.Off,"S-1-5-21-999-999-999-999");});
            });
            Test("Legacy settings default startup to tray and preserve chords",delegate{
                var json="{\"DeadzonePercent\":8,\"GlBinding\":{\"Kind\":2,\"KeyCode\":112,\"Modifiers\":1},\"GrBinding\":{\"Kind\":2,\"KeyCode\":113,\"Modifiers\":1},\"MatchLabels\":true}";
                var serializer=new DataContractJsonSerializer(typeof(AppSettings));
                using(var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))){var s=(AppSettings)serializer.ReadObject(stream);s.Validate();Check(s.StartupInTray&&s.GlBinding.KeyCode==112&&s.GrBinding.KeyCode==113,"Legacy migration");}
                var original=new AppSettings{StartupInTray=false};Check(!original.Copy().StartupInTray,"Copy startup flag");
                using(var stream=new MemoryStream()){serializer.WriteObject(stream,original);stream.Position=0;Check(!((AppSettings)serializer.ReadObject(stream)).StartupInTray,"Persist explicit false");}
            });
        }
        internal static int WindowsStartupIntegration()
        {
            string destination=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"startup-integration.json");
            string receipt=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"startup-receipt.txt");
            string name="Switch2XInputTray-Test-"+Guid.NewGuid().ToString("N");
            var events=new List<string>();
            try
            {
                Check(AppPrivileges.Elevated,"Integration test requires administrator approval");
                string exe=System.Windows.Forms.Application.ExecutablePath,sid=AppPrivileges.UserSid;
                using(var backend=new StartupRegistration.WindowsStartupBackend(name,name))
                {
                    Check(backend.ReadTask()==null&&backend.ReadRun()==null,"Unique test registration");
                    try
                    {
                        foreach(StartupMode before in Enum.GetValues(typeof(StartupMode)))
                        foreach(StartupMode after in Enum.GetValues(typeof(StartupMode)))
                        {
                            StartupTransaction.Apply(backend,before,exe,sid);StartupTransaction.Apply(backend,after,exe,sid);
                            Check((backend.ReadTask()!=null)==(after==StartupMode.Administrator),"Task transition");
                            Check((backend.ReadRun()!=null)==(after==StartupMode.Normal),"Run transition");
                            events.Add(before+" -> "+after);
                        }
                        StartupTransaction.Apply(backend,StartupMode.Administrator,exe,sid);
                        if(File.Exists(receipt))File.Delete(receipt);
                        object service=null,folder=null,task=null,run=null;
                        try
                        {
                            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));((dynamic)service).Connect();
                            folder=((dynamic)service).GetFolder(@"\");task=((dynamic)folder).GetTask(name);run=((dynamic)task).Run(null);
                            var timeout=System.Diagnostics.Stopwatch.StartNew();
                            while(!File.Exists(receipt)&&timeout.ElapsedMilliseconds<10000)System.Threading.Thread.Sleep(100);
                            Check(File.Exists(receipt)&&File.ReadAllText(receipt)=="elevated:"+sid,"Scheduled interactive elevated launch receipt");
                            events.Add("Task Run: same user, elevated token verified");
                        }
                        finally
                        {
                            foreach(object item in new[]{run,task,folder,service})if(item!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(item);
                        }
                    }
                    finally
                    {
                        backend.WriteTask(null);backend.WriteRun(null);
                        Check(backend.ReadTask()==null&&backend.ReadRun()==null,"Test registration cleanup");
                        events.Add("Temporary task and Run entry removed");
                    }
                }
                File.WriteAllText(destination,"{\"passed\":true,\"task_name\":\""+name+"\",\"transitions\":9,\"same_user_elevated_launch\":true,\"cleaned_up\":true}");
                File.WriteAllLines(Path.ChangeExtension(destination,"txt"),events);
                return 0;
            }
            catch(Exception error){File.WriteAllText(destination,"{\"passed\":false}");File.WriteAllText(Path.ChangeExtension(destination,"error.txt"),error.ToString());return 1;}
        }
    }
}
