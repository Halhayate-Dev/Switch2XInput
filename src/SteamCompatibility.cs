using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Switch2XInput
{
    internal interface ICompatibilityEnvironment
    {
        string ReadUser();
        string ReadMachine();
        void WriteUser(string value);
    }
    internal interface ICompatibilityRecordStore
    {
        CompatibilityRecord Read();
        void Write(CompatibilityRecord value);
    }
    [DataContract]
    internal sealed class CompatibilityRecord
    {
        [DataMember] public string Owner;
        [DataMember] public string BeforeUser;
        [DataMember] public string AfterUser;
        [DataMember] public bool Added;
        [DataMember] public long ChangedUtcTicks;
    }
    internal sealed class CompatibilityStatus
    {
        internal bool Available,Enabled,CanChange;
        internal string Message="";
        internal long ChangedUtcTicks;
    }
    internal sealed class SteamCompatibility
    {
        internal const string Variable="SDL_HIDAPI_IGNORE_DEVICES",Device="0x057e/0x2069";
        private const string Vendor="0x057e/0x0000";
        private readonly ICompatibilityEnvironment environment;
        private readonly ICompatibilityRecordStore records;
        private readonly string owner;
        internal SteamCompatibility(ICompatibilityEnvironment values,ICompatibilityRecordStore store,string ownerId)
        { environment=values;records=store;owner=ownerId; }
        internal static SteamCompatibility CreateDefault()
        {
            return new SteamCompatibility(new UserEnvironment(),new FileCompatibilityRecordStore(DefaultRecordPath),AppPrivileges.UserSid+"@"+Environment.MachineName);
        }
        internal static string DefaultRecordPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Switch2XInputTray","steam-compatibility.json"); } }
        // Match SDL's case-insensitive canonical VID/PID substrings exactly.
        internal static bool Excluded(string value)
        { return value!=null&&(value.IndexOf(Device,StringComparison.OrdinalIgnoreCase)>=0||value.IndexOf(Vendor,StringComparison.OrdinalIgnoreCase)>=0); }
        private CompatibilityRecord ReadOwnedRecord()
        {
            var record=records.Read();
            return record!=null&&record.Owner==owner?record:null;
        }
        private static string WithoutDevice(string value)
        {
            if(value==null)return null;
            var entries=value.Split(',').Where(entry=>!string.Equals(entry.Trim(),Device,StringComparison.OrdinalIgnoreCase)).ToArray();
            var result=string.Join(",",entries);
            return string.IsNullOrWhiteSpace(result)?null:result;
        }
        private string DisabledValue(string user,string machine,CompatibilityRecord record)
        {
            string next=WithoutDevice(user);
            if(record!=null&&record.Added&&user==record.AfterUser)next=record.BeforeUser;
            if(Excluded(next??machine))throw new InvalidOperationException(L.T("error.exclusionProtected"));
            return next;
        }
        internal CompatibilityStatus ReadStatus()
        {
            try
            {
                string user=environment.ReadUser(),machine=environment.ReadMachine();
                var record=ReadOwnedRecord();
                bool enabled=Excluded(user??machine),canChange=true;
                string message="";
                if(enabled)try{DisabledValue(user,machine,record);}catch(InvalidOperationException error){canChange=false;message=error.Message;}
                return new CompatibilityStatus{Available=true,Enabled=enabled,CanChange=canChange,Message=message,
                    ChangedUtcTicks=record!=null&&record.AfterUser==user?record.ChangedUtcTicks:0};
            }
            catch(Exception error){return new CompatibilityStatus{Available=false,Message=L.T("error.settingReadPrefix")+error.Message};}
        }
        internal bool SetEnabled(bool enabled)
        {
            string before=environment.ReadUser(),machine=environment.ReadMachine();
            var previous=records.Read();var owned=previous!=null&&previous.Owner==owner?previous:null;
            if(Excluded(before??machine)==enabled)return false;
            string after;
            if(enabled)
            {
                var existing=before??machine;
                after=string.IsNullOrWhiteSpace(existing)?Device:existing+","+Device;
                if(after.Length>=32767)throw new InvalidOperationException(L.T("error.exclusionLength"));
            }
            else after=DisabledValue(before,machine,owned);
            var next=new CompatibilityRecord{Owner=owner,BeforeUser=before,AfterUser=after,Added=enabled,ChangedUtcTicks=DateTime.UtcNow.Ticks};
            records.Write(next); // Persist the recovery value before changing Windows.
            try
            {
                if(environment.ReadUser()!=before||environment.ReadMachine()!=machine)throw new IOException(L.T("error.settingConcurrent"));
                environment.WriteUser(after);
                if(environment.ReadUser()!=after)throw new IOException(L.T("error.settingVerify"));
                return true;
            }
            catch(Exception original)
            {
                try
                {
                    // Do not overwrite another application's concurrent edits.
                    if(environment.ReadUser()==after)environment.WriteUser(before);
                    records.Write(previous);
                }
                catch(Exception rollback){throw new AggregateException(L.T("error.settingRollback"),original,rollback);}
                throw;
            }
        }
        internal sealed class UserEnvironment : ICompatibilityEnvironment
        {
            public string ReadUser()
            {
                using(var key=Registry.CurrentUser.OpenSubKey("Environment"))
                {
                    object value=key==null?null:key.GetValue(Variable,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if(value==null)return null;
                    if(!(value is string)||key.GetValueKind(Variable)!=RegistryValueKind.String)
                        throw new InvalidOperationException(L.T("error.environmentType"));
                    return (string)value;
                }
            }
            public string ReadMachine(){return Environment.GetEnvironmentVariable(Variable,EnvironmentVariableTarget.Machine);}
            public void WriteUser(string value)
            {
                if(value==string.Empty)
                {
                    // .NET Framework deletes empty environment values. Preserve
                    // an explicitly empty override supplied by another tool.
                    using(var key=Registry.CurrentUser.CreateSubKey("Environment"))key.SetValue(Variable,"",RegistryValueKind.String);
                    UIntPtr result;SendMessageTimeout(new IntPtr(0xffff),0x1a,UIntPtr.Zero,"Environment",2,1000,out result);
                }
                else Environment.SetEnvironmentVariable(Variable,value,EnvironmentVariableTarget.User);
            }
            [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window,uint message,UIntPtr parameter,string data,uint flags,uint timeout,out UIntPtr result);
        }
    }
    internal sealed class FileCompatibilityRecordStore : ICompatibilityRecordStore
    {
        private readonly string path;
        internal FileCompatibilityRecordStore(string file){path=file;}
        public CompatibilityRecord Read()
        {
            if(!File.Exists(path))return null;
            using(var stream=File.OpenRead(path))return (CompatibilityRecord)new DataContractJsonSerializer(typeof(CompatibilityRecord)).ReadObject(stream);
        }
        public void Write(CompatibilityRecord value)
        {
            if(value==null){if(File.Exists(path))File.Delete(path);return;}
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary=path+".tmp";
            using(var stream=File.Create(temporary))new DataContractJsonSerializer(typeof(CompatibilityRecord)).WriteObject(stream,value);
            if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
        }
    }
}
