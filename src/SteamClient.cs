using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Switch2XInput
{
    internal sealed class SteamClientState
    {
        internal string Executable,Message="";
        internal bool Running,RestartRequired;
    }
    internal static class SteamClient
    {
        internal static string Executable()
        {
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                var root=key==null?null:key.GetValue("SteamPath") as string;
                if(string.IsNullOrWhiteSpace(root))return null;
                var exe=Path.Combine(Path.GetFullPath(root.Replace('/','\\')),"steam.exe");
                return File.Exists(exe)?exe:null;
            }
        }
        internal static SteamClientState Read(long changedUtcTicks)
        {
            var state=new SteamClientState();
            try
            {
                state.Executable=Executable();
                int session=Process.GetCurrentProcess().SessionId;
                foreach(var process in Process.GetProcessesByName("steam"))using(process)
                {
                    if(process.SessionId!=session)continue;
                    state.Running=true;
                    if(changedUtcTicks>0&&process.StartTime.ToUniversalTime().Ticks<changedUtcTicks)state.RestartRequired=true;
                }
            }
            catch(Exception error){state.Message=L.T("error.steamReadPrefix")+error.Message;}
            return state;
        }
        private static void CheckGames()
        {
            using(var apps=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps"))
            {
                if(apps==null)return;
                foreach(string name in apps.GetSubKeyNames())using(var app=apps.OpenSubKey(name))
                    if(app!=null&&Convert.ToInt32(app.GetValue("Running",0))==1)
                        throw new InvalidOperationException(L.T("error.steamGameRunning"));
            }
        }
        // Invoked on a worker thread. The shutdown request is graceful; no
        // process is killed if Steam refuses to close or displays a prompt.
        internal static void RestartOrStart()
        {
            string exe=Executable();
            if(exe==null)throw new FileNotFoundException(L.T("error.steamMissing"));
            CheckGames();
            var processes=Process.GetProcessesByName("steam");
            int session=Process.GetCurrentProcess().SessionId;
            try
            {
                bool running=false;
                foreach(var process in processes)if(process.SessionId==session)running=true;
                if(running)
                {
                    using(var request=Process.Start(new ProcessStartInfo(exe,"-shutdown"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(exe)})) { }
                    var watch=Stopwatch.StartNew();
                    foreach(var process in processes)if(process.SessionId==session)
                    {
                        int remaining=Math.Max(0,15000-(int)watch.ElapsedMilliseconds);
                        if(!process.WaitForExit(remaining))throw new IOException(L.T("error.steamShutdown"));
                    }
                }
                LaunchThroughDesktop(exe,"-silent");
            }
            finally{foreach(var process in processes)process.Dispose();}
        }
        internal static void LaunchThroughDesktop(string exe,string arguments)
        {
            if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA){LaunchDesktopCore(exe,arguments);return;}
            Exception failure=null;
            var thread=new Thread(delegate(){try{LaunchDesktopCore(exe,arguments);}catch(Exception error){failure=error;}}){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
            if(failure!=null)throw new IOException(failure.Message,failure);
        }
        private static void LaunchDesktopCore(string exe,string arguments)
        {
            object windows=null,desktop=null,document=null,shell=null;
            try
            {
                windows=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
                object location=0,root=0;int hwnd;
                desktop=((dynamic)windows).FindWindowSW(ref location,ref root,8,out hwnd,1);
                if(desktop==null)throw new IOException(L.T("error.desktopMissing"));
                AppPrivileges.CheckDesktopUser(new IntPtr(hwnd));
                document=((dynamic)desktop).Document;shell=((dynamic)document).Application;
                ((dynamic)shell).ShellExecute(exe,arguments,Path.GetDirectoryName(exe),"open",1);
            }
            finally{foreach(object item in new[]{shell,document,desktop,windows})if(item!=null&&Marshal.IsComObject(item))Marshal.ReleaseComObject(item);}
        }
    }
}
