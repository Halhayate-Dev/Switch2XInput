using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Switch2XInput
{
    internal enum StartupMode { Off, Normal, Administrator }

    // Adapted from PadOrbit's per-user startup registration and rollback design.
    internal static class StartupTask
    {
        internal const string Description = "Switch2XInput Tray elevated startup v1";
        internal static readonly XNamespace Namespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        internal static string Name(string sid)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(sid, @"^S-1-\d+(?:-\d+)+$")) throw new ArgumentException(L.T("error.userSid"));
            return "Switch2XInputTray-" + sid;
        }
        private static XElement E(string name, params object[] values) { return new XElement(Namespace + name, values); }
        internal static void ValidatePath(string executable)
        {
            if (string.IsNullOrWhiteSpace(executable) || executable.IndexOfAny(new[] {'\r','\n','"'}) >= 0 ||
                !Path.IsPathRooted(executable) || !string.Equals(Path.GetFullPath(executable), executable, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(L.T("error.startupPath"));
        }
        internal static string Command(string executable)
        {
            string command = "\"" + executable + "\" --startup";
            if (command.Length > 260) throw new ArgumentException(L.T("error.startupPathLength"));
            ValidatePath(executable);
            return command;
        }
        internal static string Create(string executable, string sid)
        {
            Name(sid); ValidatePath(executable);
            return new XDocument(E("Task", new XAttribute("version", "1.4"),
                E("RegistrationInfo", E("Description", Description), E("Author", sid)),
                E("Triggers", E("LogonTrigger", E("Enabled", "true"), E("UserId", sid))),
                E("Principals", E("Principal", new XAttribute("id", "Switch2XInput"), E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "HighestAvailable"))),
                E("Settings", E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", "false"), E("StopIfGoingOnBatteries", "false"),
                    E("AllowHardTerminate", "false"), E("StartWhenAvailable", "true"), E("RunOnlyIfNetworkAvailable", "false"), E("AllowStartOnDemand", "true"),
                    E("Enabled", "true"), E("ExecutionTimeLimit", "PT0S")),
                E("Actions", new XAttribute("Context", "Switch2XInput"), E("Exec", E("Command", executable), E("Arguments", "--startup"), E("WorkingDirectory", Path.GetDirectoryName(executable)))))).ToString();
        }
        private static string Value(XElement element, string name) { return element == null || element.Element(Namespace + name) == null ? null : element.Element(Namespace + name).Value; }
        internal static bool IsOwned(string xml, string sid)
        {
            var root = XDocument.Parse(xml).Root;
            if (root == null) return false;
            var principals = root.Element(Namespace + "Principals");
            return Value(root.Element(Namespace + "RegistrationInfo"), "Description") == Description && principals != null &&
                principals.Elements().Count() == 1 && Value(principals.Element(Namespace + "Principal"), "UserId") == sid;
        }
        internal static string NormalizeAccountNames(string xml, string sid, Func<string,string> resolve)
        {
            var document = XDocument.Parse(xml); var root = document.Root;
            if (root == null) return xml;
            bool changed = false;
            foreach (var user in root.Descendants(Namespace + "UserId"))
            {
                if (user.Value == sid || user.Value.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(resolve(user.Value), sid, StringComparison.OrdinalIgnoreCase)) { user.Value = sid; changed = true; }
            }
            return changed ? document.ToString() : xml;
        }
        internal static bool Matches(string xml, string executable, string sid)
        {
            if (!IsOwned(xml, sid)) return false;
            var root = XDocument.Parse(xml).Root;
            var principal = root.Element(Namespace + "Principals").Element(Namespace + "Principal");
            var triggers = root.Element(Namespace + "Triggers"); var actions = root.Element(Namespace + "Actions");
            var settings = root.Element(Namespace + "Settings"); var exec = actions == null ? null : actions.Element(Namespace + "Exec");
            var trigger = triggers == null ? null : triggers.Element(Namespace + "LogonTrigger");
            return Value(principal,"LogonType") == "InteractiveToken" && Value(principal,"RunLevel") == "HighestAvailable" &&
                triggers != null && triggers.Elements().Count() == 1 && Value(trigger,"UserId") == sid && Value(trigger,"Enabled") != "false" &&
                Value(settings,"Enabled") != "false" && Value(settings,"ExecutionTimeLimit") == "PT0S" &&
                Value(settings,"DisallowStartIfOnBatteries") == "false" && Value(settings,"StopIfGoingOnBatteries") == "false" &&
                actions != null && actions.Elements().Count() == 1 &&
                string.Equals(Value(exec,"Command"), executable, StringComparison.OrdinalIgnoreCase) && Value(exec,"Arguments") == "--startup" &&
                string.Equals(Value(exec,"WorkingDirectory"), Path.GetDirectoryName(executable), StringComparison.OrdinalIgnoreCase);
        }
    }
    internal interface IStartupBackend
    {
        string ReadTask(); string ReadRun(); void WriteTask(string xml); void WriteRun(string command);
    }
    internal static class StartupTransaction
    {
        internal static void Apply(IStartupBackend backend, StartupMode mode, string executable, string sid)
        {
            if (!Enum.IsDefined(typeof(StartupMode),mode)) throw new ArgumentException(L.T("error.startupMode"));
            var oldTask = backend.ReadTask(); var oldRun = backend.ReadRun();
            if (oldTask != null && !StartupTask.IsOwned(oldTask,sid)) throw new InvalidOperationException(L.T("error.taskCollision"));
            string desiredTask = mode == StartupMode.Administrator ? StartupTask.Create(executable,sid) : null;
            string desiredRun = mode == StartupMode.Normal ? StartupTask.Command(executable) : null;
            try
            {
                if (mode == StartupMode.Administrator)
                {
                    backend.WriteTask(desiredTask);
                    if (!StartupTask.Matches(backend.ReadTask() ?? "<missing/>",executable,sid)) throw new IOException(L.T("error.adminTaskVerify"));
                    backend.WriteRun(null);
                }
                else { backend.WriteRun(desiredRun); backend.WriteTask(null); }
                var task = backend.ReadTask();
                if (backend.ReadRun() != desiredRun || (mode == StartupMode.Administrator ? task == null || !StartupTask.Matches(task,executable,sid) : task != null))
                    throw new IOException(L.T("error.startupChangeVerify"));
            }
            catch (Exception original)
            {
                try
                {
                    if (backend.ReadTask() != oldTask) backend.WriteTask(oldTask);
                    if (backend.ReadRun() != oldRun) backend.WriteRun(oldRun);
                }
                catch (Exception rollback) { throw new AggregateException(L.T("error.startupRollback"),original,rollback); }
                throw;
            }
        }
    }
    internal static class StartupRegistration
    {
        private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "Switch2XInputTray";
        internal static string Executable { get { return System.Windows.Forms.Application.ExecutablePath; } }
        internal static StartupMode GetMode()
        {
            using (var backend = new WindowsStartupBackend())
            {
                string task = backend.ReadTask(); string run = backend.ReadRun();
                if (task != null)
                {
                    if (!StartupTask.IsOwned(task,AppPrivileges.UserSid)) throw new InvalidOperationException(L.T("error.startupTaskCollision"));
                    if (!StartupTask.Matches(task,Executable,AppPrivileges.UserSid)) throw new InvalidOperationException(L.T("error.startupMoved"));
                    return StartupMode.Administrator;
                }
                return string.IsNullOrEmpty(run) ? StartupMode.Off : StartupMode.Normal;
            }
        }
        internal static async Task SetModeAsync(StartupMode mode)
        {
            if (!Enum.IsDefined(typeof(StartupMode),mode)) throw new ArgumentException(L.T("error.startupMode"));
            if (mode == StartupMode.Administrator && !AppPrivileges.CanElevate) throw new InvalidOperationException(L.T("error.startupAdminUser"));
            bool hasTask;
            using (var backend = new WindowsStartupBackend())
            {
                string task = backend.ReadTask(), run = backend.ReadRun(); hasTask = task != null;
                if (mode == StartupMode.Off && !hasTask && run == null) return;
                if (mode == StartupMode.Normal && !hasTask && run == StartupTask.Command(Executable)) return;
                if (mode == StartupMode.Administrator && hasTask && run == null && StartupTask.Matches(task,Executable,AppPrivileges.UserSid)) return;
            }
            if (!AppPrivileges.Elevated && (mode == StartupMode.Administrator || hasTask))
            {
                var start = new ProcessStartInfo(Executable,"--configure-startup " + (int)mode + " " + AppPrivileges.UserSid) {
                    UseShellExecute = true, Verb = "runas", WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory };
                using (var helper = Process.Start(start))
                {
                    if (helper == null) throw new IOException(L.T("error.startupHelper"));
                    await Task.Run(delegate { helper.WaitForExit(); });
                    if (helper.ExitCode != 0) throw new IOException(L.T("error.startupConfiguration"));
                }
            }
            else Apply(mode,AppPrivileges.UserSid);
            if (GetMode() != mode) throw new IOException(L.T("error.startupVerify"));
        }
        internal static void Apply(StartupMode mode, string expectedSid)
        {
            if (expectedSid != AppPrivileges.UserSid) throw new InvalidOperationException(L.T("error.startupOtherUser"));
            using (var backend = new WindowsStartupBackend())
            {
                if ((mode == StartupMode.Administrator || backend.ReadTask() != null) && !AppPrivileges.Elevated) throw new UnauthorizedAccessException(L.T("error.startupPrivilege"));
                StartupTransaction.Apply(backend,mode,Executable,expectedSid);
            }
        }
        internal static void ValidateTaskDefinition()
        {
            object service = null, definition = null;
            try
            {
                service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); ((dynamic)service).Connect();
                definition = ((dynamic)service).NewTask(0); ((dynamic)definition).XmlText = StartupTask.Create(Executable,AppPrivileges.UserSid);
                string xml = StartupTask.NormalizeAccountNames((string)((dynamic)definition).XmlText,AppPrivileges.UserSid,ResolveUserSid);
                if (!StartupTask.Matches(xml,Executable,AppPrivileges.UserSid)) throw new IOException(L.T("error.taskDefinition"));
            }
            finally { if (definition != null) Marshal.ReleaseComObject(definition); if (service != null) Marshal.ReleaseComObject(service); }
        }
        private static string ResolveUserSid(string account)
        {
            try { return ((SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier))).Value; }
            catch (IdentityNotMappedException) { return null; }
            catch (ArgumentException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        internal sealed class WindowsStartupBackend : IStartupBackend, IDisposable
        {
            private readonly object service, folder;
            private readonly string sid = AppPrivileges.UserSid;
            private readonly string taskName, valueName;
            internal WindowsStartupBackend() : this(StartupTask.Name(AppPrivileges.UserSid),ValueName) { }
            internal WindowsStartupBackend(string registeredTaskName,string registeredValueName)
            {
                taskName=registeredTaskName;valueName=registeredValueName;
                service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                try { ((dynamic)service).Connect(); folder = ((dynamic)service).GetFolder(@"\"); }
                catch { Marshal.ReleaseComObject(service); throw; }
            }
            public string ReadTask()
            {
                object task = null;
                try { task = ((dynamic)folder).GetTask(taskName); return StartupTask.NormalizeAccountNames((string)((dynamic)task).Xml,sid,ResolveUserSid); }
                catch (Exception error) { if (error.HResult == unchecked((int)0x80070002) || error.HResult == unchecked((int)0x80070003)) return null; throw; }
                finally { if (task != null) Marshal.ReleaseComObject(task); }
            }
            public string ReadRun()
            {
                using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    object value = key == null ? null : key.GetValue(valueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (value == null) return null;
                    if (!(value is string) || key.GetValueKind(valueName) != RegistryValueKind.String) throw new InvalidOperationException(L.T("error.startupRegistrationType"));
                    return (string)value;
                }
            }
            public void WriteRun(string command)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(KeyPath))
                { if (command == null) key.DeleteValue(valueName,false); else key.SetValue(valueName,command,RegistryValueKind.String); }
            }
            public void WriteTask(string xml)
            {
                if (xml == null) { if (ReadTask() != null) ((dynamic)folder).DeleteTask(taskName,0); return; }
                if (!StartupTask.IsOwned(xml,sid)) throw new InvalidOperationException(L.T("error.taskInvalid"));
                string security = "O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;" + sid + ")";
                object task = ((dynamic)folder).RegisterTask(taskName,xml,6,sid,null,3,security);
                Marshal.ReleaseComObject(task);
            }
            public void Dispose() { Marshal.ReleaseComObject(folder); Marshal.ReleaseComObject(service); }
        }
    }
}
