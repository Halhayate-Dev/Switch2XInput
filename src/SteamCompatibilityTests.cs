using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace Switch2XInput
{
    internal static partial class Tests
    {
        private sealed class FakeCompatibilityEnvironment : ICompatibilityEnvironment
        {
            internal string User,Machine;
            internal int Writes,UserReads;
            internal bool FailWrite,MutateBeforeFailure,FailRead;
            internal Action OnSecondRead,AfterWrite;
            public string ReadUser()
            {
                if(FailRead)throw new IOException("Read denied");
                UserReads++;if(UserReads==2&&OnSecondRead!=null)OnSecondRead();return User;
            }
            public string ReadMachine(){return Machine;}
            public void WriteUser(string value)
            {
                Writes++;
                if(FailWrite){FailWrite=false;if(MutateBeforeFailure)User=value;throw new IOException("Write failed");}
                User=value;if(AfterWrite!=null)AfterWrite();
            }
        }
        private sealed class FakeCompatibilityRecords : ICompatibilityRecordStore
        {
            internal CompatibilityRecord Value;
            internal bool Fail;
            internal int Writes;
            public CompatibilityRecord Read(){return Value;}
            public void Write(CompatibilityRecord value){Writes++;if(Fail)throw new IOException("Record failed");Value=value;}
        }
        private static SteamCompatibility Compatibility(FakeCompatibilityEnvironment env,FakeCompatibilityRecords records)
        {return new SteamCompatibility(env,records,"test-user@machine");}
        private static void SteamCompatibilityTests()
        {
            const string target=SteamCompatibility.Device;
            Test("Steam exclusion matching follows SDL canonical strings and vendor wildcard",delegate{
                foreach(string value in new[]{target,"0X057E/0X2069","0x057e/0x0000","0x1234/0xabcd,"+target})Check(SteamCompatibility.Excluded(value),"SDL match");
                foreach(string value in new[]{null,"057e/2069","0x057e / 0x2069","0x057e/0x2068","0x045e/0x028e"})Check(!SteamCompatibility.Excluded(value),"SDL non-match");
            });
            Test("Native Steam setting preserves other devices and restores original formatting",delegate{
                var env=new FakeCompatibilityEnvironment{User="0x1234/0xabcd, 0x5678/0x1111 "};var records=new FakeCompatibilityRecords();var service=Compatibility(env,records);
                string before=env.User;service.SetEnabled(true);Check(env.User==before+","+target&&service.ReadStatus().Enabled,"Enable");
                service.SetEnabled(false);Check(env.User==before&&!service.ReadStatus().Enabled,"Disable");
            });
            Test("Inherited machine exclusions are preserved and user override is removed on undo",delegate{
                var env=new FakeCompatibilityEnvironment{Machine="0x1234/0xabcd"};var records=new FakeCompatibilityRecords();var service=Compatibility(env,records);
                service.SetEnabled(true);Check(env.User==env.Machine+","+target,"Inherited list");
                env.Machine+=",0x5678/0x1111";
                service.SetEnabled(false);Check(env.User==null&&env.Machine.Contains("0x5678"),"Follow updated machine list");
            });
            Test("Existing standalone configuration can be disabled without a script backup",delegate{
                var env=new FakeCompatibilityEnvironment{User=target};var service=Compatibility(env,new FakeCompatibilityRecords());
                Check(service.ReadStatus().Enabled&&service.ReadStatus().CanChange,"Adopt installed setting");service.SetEnabled(false);Check(env.User==null,"Remove own device only");
                service.SetEnabled(true);service.SetEnabled(false);Check(env.User==null,"Repeat enable/disable");
            });
            Test("An existing empty user override is restored rather than exposing machine settings",delegate{
                var env=new FakeCompatibilityEnvironment{User="",Machine=target};var service=Compatibility(env,new FakeCompatibilityRecords());
                Check(!service.ReadStatus().Enabled,"Empty user override");service.SetEnabled(true);service.SetEnabled(false);Check(env.User=="","Restore empty user override");
            });
            Test("Already configured Steam modes do not write or replace recovery state",delegate{
                var env=new FakeCompatibilityEnvironment{User=target};var records=new FakeCompatibilityRecords();var service=Compatibility(env,records);
                Check(!service.SetEnabled(true)&&env.Writes==0&&records.Writes==0,"Enable no-op");
                env.User=null;Check(!service.SetEnabled(false)&&env.Writes==0&&records.Writes==0,"Disable no-op");
            });
            Test("Machine and vendor-wide exclusions are not removed by the app",delegate{
                foreach(bool machine in new[]{false,true}){
                    var env=new FakeCompatibilityEnvironment{User=machine?null:"0x057e/0x0000",Machine=machine?target:null};var service=Compatibility(env,new FakeCompatibilityRecords());
                    Check(service.ReadStatus().Enabled&&!service.ReadStatus().CanChange,"Read-only broad setting");
                    Throws<InvalidOperationException>(delegate{service.SetEnabled(false);});Check(env.Writes==0,"Protected setting unchanged");
                }
            });
            Test("Disabling does not expose an inherited machine exclusion unexpectedly",delegate{
                var env=new FakeCompatibilityEnvironment{User=target,Machine=target};var service=Compatibility(env,new FakeCompatibilityRecords());
                Throws<InvalidOperationException>(delegate{service.SetEnabled(false);});Check(env.User==target&&env.Writes==0,"Machine fallback protection");
                env.User="0x1234/0xabcd,"+target;service.SetEnabled(false);Check(env.User=="0x1234/0xabcd","Existing user override can remain");
            });
            Test("Later additions by other applications survive disabling Steam compatibility",delegate{
                var env=new FakeCompatibilityEnvironment{User="0x1234/0xabcd"};var service=Compatibility(env,new FakeCompatibilityRecords());service.SetEnabled(true);
                env.User+=",0x5678/0x1111";service.SetEnabled(false);Check(env.User=="0x1234/0xabcd,0x5678/0x1111","Concurrent additions");
            });
            Test("Failed and partially applied environment writes roll back the setting and record",delegate{
                foreach(bool partial in new[]{false,true}){
                    var env=new FakeCompatibilityEnvironment{User="0x1234/0xabcd",FailWrite=true,MutateBeforeFailure=partial};var previous=new CompatibilityRecord{Owner="old"};var records=new FakeCompatibilityRecords{Value=previous};
                    Throws<IOException>(delegate{Compatibility(env,records).SetEnabled(true);});Check(env.User=="0x1234/0xabcd"&&records.Value==previous,"Rollback");
                }
            });
            Test("Recovery record failure leaves Windows environment untouched",delegate{
                var env=new FakeCompatibilityEnvironment();var records=new FakeCompatibilityRecords{Fail=true};
                Throws<IOException>(delegate{Compatibility(env,records).SetEnabled(true);});Check(env.User==null&&env.Writes==0,"No environment mutation");
            });
            Test("Concurrent edits detected before saving are never overwritten",delegate{
                var env=new FakeCompatibilityEnvironment{User="0x1234/0xabcd"};env.OnSecondRead=delegate{env.User="0x5678/0x1111";};var records=new FakeCompatibilityRecords();
                Throws<IOException>(delegate{Compatibility(env,records).SetEnabled(true);});Check(env.User=="0x5678/0x1111"&&env.Writes==0&&records.Value==null,"Preflight race");
            });
            Test("Verification failure preserves a concurrent external environment edit",delegate{
                var env=new FakeCompatibilityEnvironment();env.AfterWrite=delegate{env.User="external";};var records=new FakeCompatibilityRecords();
                Throws<IOException>(delegate{Compatibility(env,records).SetEnabled(true);});Check(env.User=="external"&&env.Writes==1&&records.Value==null,"Concurrent edit after save");
            });
            Test("Foreign recovery records cannot replace this user's environment",delegate{
                var env=new FakeCompatibilityEnvironment{User=target};var records=new FakeCompatibilityRecords{Value=new CompatibilityRecord{Owner="other-user@machine",BeforeUser="foreign",AfterUser=target,Added=true}};
                Compatibility(env,records).SetEnabled(false);Check(env.User==null,"Foreign recovery ignored");
            });
            Test("Unreadable Steam configuration is shown as unavailable rather than disabled",delegate{
                var state=Compatibility(new FakeCompatibilityEnvironment{FailRead=true},new FakeCompatibilityRecords()).ReadStatus();
                Check(!state.Available&&!state.CanChange&&state.Message.Contains("Read denied"),"Read error status");
            });
            Test("Noncanonical existing entries are preserved while adding a usable SDL exclusion",delegate{
                var env=new FakeCompatibilityEnvironment{User="057e/2069"};var service=Compatibility(env,new FakeCompatibilityRecords());service.SetEnabled(true);
                Check(env.User=="057e/2069,"+target,"Append canonical pair");service.SetEnabled(false);Check(env.User=="057e/2069","Keep preexisting entry");
            });
        }
        private static void WindowsSteamCompatibilityTest(string destination)
        {
            Directory.CreateDirectory(destination);
            var env=new SteamCompatibility.UserEnvironment();string before=env.ReadUser(),machine=env.ReadMachine();
            Check(before==SteamCompatibility.Device,"Integration test expects the previously configured single Switch 2 exclusion");
            var service=new SteamCompatibility(env,new FileCompatibilityRecordStore(Path.Combine(destination,"record.json")),AppPrivileges.UserSid+"@"+Environment.MachineName);
            try
            {
                Check(service.ReadStatus().Enabled,"Existing enabled state");service.SetEnabled(false);Check(!service.ReadStatus().Enabled,"Disable through native implementation");
                service.SetEnabled(true);Check(service.ReadStatus().Enabled&&env.ReadUser()==before&&env.ReadMachine()==machine,"Enable and preserve environment");
                File.WriteAllText(Path.Combine(destination,"result.json"),"{\"passed\":true,\"native_disable_enable_verified\":true,\"original_environment_restored\":true}");
            }
            finally
            {
                if(env.ReadUser()!=before)
                {
                    if(env.ReadUser()!=null&&env.ReadUser()!=SteamCompatibility.Device)throw new IOException("Environment changed externally; refusing to overwrite it.");
                    env.WriteUser(before);
                }
            }
            Console.WriteLine("PASS native Windows user environment disable/enable and restore");
        }
    }
}
