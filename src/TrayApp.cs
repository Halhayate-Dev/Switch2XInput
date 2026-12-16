using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Switch2XInput Tray")]
[assembly: AssemblyDescription("Switch 2 Pro Controller USB to XInput tray application")]
[assembly: AssemblyVersion("0.6.1.0")]
[assembly: AssemblyFileVersion("0.6.1.0")]

namespace Switch2XInput
{
    internal static class IconFactory
    {
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        internal static Icon Create(Color accent)
        {
            using (var bitmap = new Bitmap(64, 64))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var body = new SolidBrush(Color.FromArgb(37, 47, 64)))
            using (var white = new SolidBrush(Color.White))
            using (var color = new SolidBrush(accent))
            using (var pen = new Pen(Color.White, 4))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(9, 23, 13, 12, 24, 16, 32, 18);
                    path.AddBezier(32, 18, 40, 16, 51, 12, 55, 23);
                    path.AddBezier(55, 23, 68, 56, 48, 58, 42, 44);
                    path.AddLine(42, 44, 22, 44);
                    path.AddBezier(22, 44, 16, 58, -4, 56, 9, 23);
                    path.CloseFigure(); graphics.FillPath(body, path);
                }
                graphics.DrawLine(pen, 15, 30, 29, 30); graphics.DrawLine(pen, 22, 23, 22, 37);
                graphics.FillEllipse(white, 44, 24, 6, 6); graphics.FillEllipse(white, 38, 31, 6, 6);
                graphics.FillEllipse(color, 43, 45, 18, 18);
                IntPtr handle = bitmap.GetHicon();
                try { using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
    }

    internal sealed class CommandWindow : NativeWindow, IDisposable
    {
        internal static readonly uint ShowMessage = Native.RegisterWindowMessage("Switch2XInputTray.ShowSettings.01");
        private readonly Action show;
        internal CommandWindow(Action action)
        {
            show = action;
            CreateHandle(new CreateParams { Caption = "Switch2XInputTray.Commands" });
            // Permit only this UI-open notification from the user's normal
            // launcher when the existing instance is elevated.
            if(AppPrivileges.Elevated&&!Native.ChangeWindowMessageFilterEx(Handle,ShowMessage,1,IntPtr.Zero))
                AppLog.Write(L.T("log.settingsNotification"));
        }
        protected override void WndProc(ref Message message)
        {
            if ((uint)message.Msg == ShowMessage) show();
            base.WndProc(ref message);
        }
        public void Dispose() { DestroyHandle(); }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly BridgeService bridge=new BridgeService();
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu=new ContextMenuStrip();
        private readonly ToolStripMenuItem toggle,statusItem,administrator,openSettings,steamSettings,login,quit;
        private readonly ToolStripMenuItem[] startupItems=new ToolStripMenuItem[3];
        private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=250};
        private readonly Icon connectedIcon=IconFactory.Create(Color.FromArgb(52,199,112));
        private readonly Icon waitingIcon=IconFactory.Create(Color.FromArgb(193,174,255));
        private readonly Icon stoppedIcon=IconFactory.Create(Color.FromArgb(158,163,173));
        private readonly CommandWindow commands;
        private readonly SteamCompatibility steamCompatibility=SteamCompatibility.CreateDefault();
        private CompatibilityStatus compatibilityStatus;
        private SteamClientState steamClientState;
        private DateTime nextSteamRead=DateTime.MinValue;
        private string steamNotice="";
        private SettingsForm form;
        private AppSettings settings;
        private StartupMode? startupMode;
        private string startupWarning="";
        private bool busy,exiting,disposed;
        internal TrayContext(bool showSettings,AppSettings launchSettings)
        {
            settings=launchSettings.Copy();ReadStartup();ReadSteam();
            menu.BackColor=Color.FromArgb(25,28,37);menu.ForeColor=Color.FromArgb(237,237,245);menu.RenderMode=ToolStripRenderMode.System;
            statusItem=new ToolStripMenuItem(L.T("status.preparing")){Enabled=false};
            menu.Items.Add(statusItem);menu.Items.Add(new ToolStripSeparator());
            openSettings=new ToolStripMenuItem(L.T("menu.openSettings"),null,delegate{ShowSettings();});menu.Items.Add(openSettings);
            steamSettings=new ToolStripMenuItem(L.T("menu.steam"),null,delegate{ShowSteamSettings();});menu.Items.Add(steamSettings);
            toggle=new ToolStripMenuItem(L.T("action.start"),null,async delegate{await ToggleAsync();});menu.Items.Add(toggle);
            login=new ToolStripMenuItem(L.T("menu.windowsStartup"));
            var names=new[]{L.T("startup.off"),L.T("startup.normal"),L.T("startup.admin")};
            for(int i=0;i<3;i++) { var mode=(StartupMode)i;startupItems[i]=new ToolStripMenuItem(names[i],null,async delegate{await SetStartupAsync(mode);});login.DropDownItems.Add(startupItems[i]); }
            menu.Items.Add(login);
            administrator=new ToolStripMenuItem(L.T("action.elevate"),null,async delegate{await RestartElevatedAsync();});menu.Items.Add(administrator);
            menu.Items.Add(new ToolStripSeparator());quit=new ToolStripMenuItem(L.T("action.exit"),null,async delegate{await ExitAsync();});menu.Items.Add(quit);
            menu.Opening+=delegate{ReadStartup();ReadSteam();Refresh();};
            tray=new NotifyIcon{Text="Switch2XInput",Icon=waitingIcon,ContextMenuStrip=menu,Visible=true};
            tray.DoubleClick+=delegate{ShowSettings();};commands=new CommandWindow(ShowSettings);
            timer.Tick+=delegate{Refresh();};timer.Start();
            if(settings.StartConversionOnLaunch)bridge.Start(settings);
            if(showSettings)ShowSettings();
            AppLog.Write(L.T("log.launch",L.Version,AppPrivileges.Elevated?L.T("privilege.admin"):L.T("privilege.normal")));
        }
        private void ReadSteam()
        {
            compatibilityStatus=steamCompatibility.ReadStatus();
            steamClientState=SteamClient.Read(compatibilityStatus.ChangedUtcTicks);
            nextSteamRead=DateTime.UtcNow.AddSeconds(2);
        }
        internal void ShowSteamSettings(){ShowSettings();if(form!=null)form.ShowSteamPage();}
        internal async Task SetSteamCompatibilityAsync(bool enabled)
        {
            if(busy||exiting)return;busy=true;Refresh();
            try
            {
                await Task.Run(delegate{steamCompatibility.SetEnabled(enabled);});
                ReadSteam();
                steamNotice=enabled?L.T("steam.enabledNotice"):L.T("steam.disabledNotice");
                steamNotice+=steamClientState.Running?L.T("steam.restartSuffix"):L.T("steam.nextLaunchSuffix");
                AppLog.Write(steamNotice);
            }
            catch(Exception error){steamNotice=L.T("error.settingChangePrefix")+error.Message;ShowError(error);}
            finally{busy=false;ReadSteam();Refresh();}
        }
        internal async Task RestartSteamAsync()
        {
            if(busy||exiting)return;busy=true;steamNotice=L.T("steam.restarting");Refresh();
            try{await Task.Run(delegate{SteamClient.RestartOrStart();});steamNotice=L.T("steam.launching");}
            catch(Exception error){steamNotice=error.Message;ShowError(error);}
            finally{busy=false;ReadSteam();Refresh();}
        }
        private void ReadStartup()
        {
            try{startupMode=StartupRegistration.GetMode();startupWarning="";}
            catch(Exception error){startupMode=null;startupWarning=L.T("error.registrationReadPrefix")+error.Message;AppLog.Write(startupWarning);}
        }
        internal void ShowSettings()
        {
            if(exiting)return;
            bool initialize=form==null||form.IsDisposed||!form.Visible;
            if(form==null||form.IsDisposed)form=new SettingsForm(this);
            if(initialize){ReadStartup();form.SetSettings(settings,startupMode,startupWarning);}
            form.Show();form.WindowState=FormWindowState.Normal;form.Activate();Refresh();
        }
        private void Refresh()
        {
            if(exiting||disposed)return;
            if(!busy&&DateTime.UtcNow>=nextSteamRead)ReadSteam();
            var state=bridge.Snapshot;
            tray.Icon=state.Connected?connectedIcon:bridge.Running?waitingIcon:stoppedIcon;
            tray.Text=state.Connected?L.T("tray.converting"):bridge.Running?L.T("tray.waiting"):L.T("tray.stopped");
            statusItem.Text=state.Connected && state.ProfilePath!=null ? L.T("profile.active",Path.GetFileName(state.ProfilePath).Replace("&","&&")) : state.Connected?L.T("status.connectedConverting"):bridge.Running?L.T("status.waitingController"):L.T("status.stopped");
            toggle.Text=bridge.Running?L.T("action.stop"):L.T("action.start");toggle.Enabled=!busy;
            administrator.Enabled=!busy&&!AppPrivileges.Elevated;
            for(int i=0;i<3;i++){startupItems[i].Checked=startupMode==(StartupMode)i;startupItems[i].Enabled=!busy;}
            if(form!=null&&!form.IsDisposed){form.UpdateState(state,bridge.Running,busy);form.UpdateSteamState(compatibilityStatus,steamClientState,busy,steamNotice);}
        }
        internal bool HasSavedProfile(string path)
        { return path==null || settings.Profiles.Exists(p=>string.Equals(p.Executable,path,StringComparison.OrdinalIgnoreCase)); }
        internal async Task ToggleAsync()
        {
            if(busy||exiting)return;busy=true;Refresh();
            try{if(bridge.Running)await bridge.StopAsync();else bridge.Start(settings);}
            catch(Exception error){ShowError(error);}
            finally{busy=false;Refresh();}
        }
        private async Task SetStartupAsync(StartupMode mode)
        {
            if(busy||exiting)return;busy=true;Refresh();
            try{await StartupRegistration.SetModeAsync(mode);}
            catch(System.ComponentModel.Win32Exception error){if(error.NativeErrorCode!=1223)ShowError(error);else AppLog.Write(L.T("log.startupCancelled"));}
            catch(Exception error){ShowError(error);}
            finally{ReadStartup();busy=false;if(form!=null&&!form.IsDisposed)form.SetSettings(settings,startupMode,startupWarning);Refresh();}
        }
        internal async Task ApplyAsync(AppSettings next,StartupMode? mode)
        {
            if(busy||exiting)return;busy=true;Refresh();
            try
            {
                next.Validate();SettingsStore.Save(next);
                try{if(mode.HasValue)await StartupRegistration.SetModeAsync(mode.Value);}
                catch{SettingsStore.Save(settings);throw;}
                bool running=bridge.Running;
                await bridge.StopAsync();
                bool languageChanged=!string.Equals(settings.Language,next.Language,StringComparison.OrdinalIgnoreCase);
                settings=next.Copy();
                if(languageChanged){L.Select(settings.Language);RefreshLanguage(settings,mode);}
                if(running&&!exiting)bridge.Start(settings);
                if(form!=null)form.Saved();
            }
            catch(System.ComponentModel.Win32Exception error)
            {
                if(error.NativeErrorCode!=1223)ShowError(error);
                else{AppLog.Write(L.T("log.startupCancelled"));if(form!=null)form.SetSettings(settings,startupMode,startupWarning);}
            }
            catch(Exception error){ShowError(error);}
            finally{ReadStartup();busy=false;Refresh();}
        }
        private void RefreshLanguage(AppSettings draft,StartupMode? mode)
        {
            bridge.RefreshLanguage();steamNotice="";ReadStartup();ReadSteam();
            openSettings.Text=L.T("menu.openSettings");steamSettings.Text=L.T("menu.steam");
            login.Text=L.T("menu.windowsStartup");administrator.Text=L.T("action.elevate");quit.Text=L.T("action.exit");
            var keys=new[]{"startup.off","startup.normal","startup.admin"};
            for(int i=0;i<3;i++)startupItems[i].Text=L.T(keys[i]);
            if(form!=null&&!form.IsDisposed)form.RebuildLanguage(draft,mode,startupWarning);
        }
        internal async Task ReloadLanguagesAsync()
        {
            if(busy||exiting)return;
            var draft=form.GetSettings();var mode=form.SelectedStartupMode;
            busy=true;Refresh();bool running=bridge.Running;
            try
            {
                await bridge.StopAsync();L.Initialize(settings.Language);L.LogWarnings();RefreshLanguage(draft,mode);
                if(form!=null)form.Activity(L.Warnings.Length==0?L.T("language.reloaded"):L.T("language.warnings",L.Warnings.Length));
            }
            catch(Exception error){ShowError(error);}
            finally{if(running&&!exiting)bridge.Start(settings);busy=false;Refresh();}
        }
        internal async Task ExitAsync()
        {
            if(busy||exiting)return;exiting=true;toggle.Enabled=false;
            if(form!=null)form.SetExiting();
            try{await bridge.StopAsync();}catch(Exception error){ShowError(error);}
            tray.Visible=false;if(form!=null){form.AllowClose=true;form.Close();}ExitThread();
        }
        internal async Task RestartElevatedAsync()
        {
            if(busy||exiting||AppPrivileges.Elevated)return;busy=true;Refresh();
            try
            {
                var start=new ProcessStartInfo(Application.ExecutablePath,"--wait-for-exit --settings"){UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory};
                using(var child=Process.Start(start)){if(child==null)throw new IOException(L.T("error.restart"));}
                busy=false;await ExitAsync();
            }
            catch(System.ComponentModel.Win32Exception error){if(error.NativeErrorCode==1223)AppLog.Write(L.T("log.elevationCancelled"));else ShowError(error);}
            catch(Exception error){ShowError(error);}
            finally{if(!exiting){busy=false;Refresh();}}
        }
        private static void ShowError(Exception error){AppLog.Write(error.ToString());MessageBox.Show(error.Message,"Switch2XInput",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        protected override void Dispose(bool disposing)
        {
            if(disposed)return;disposed=true;
            if(disposing){timer.Stop();bridge.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();timer.Dispose();commands.Dispose();if(form!=null)form.Dispose();connectedIcon.Dispose();waitingIcon.Dispose();stoppedIcon.Dispose();AppLog.Write(L.T("log.exit"));}
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if(args.Length==2&&args[0]=="--export-icon")
            {using(Icon icon=IconFactory.Create(Color.FromArgb(193,174,255)))using(var stream=File.Create(args[1]))icon.Save(stream);return 0;}
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            bool detectedLanguage;
            var launchSettings=SettingsStore.Load(out detectedLanguage);
            L.Initialize(launchSettings.Language);L.LogWarnings();
            if(args.Length==3&&args[0]=="--configure-startup")
            {
                try{int mode;if(!int.TryParse(args[1],out mode))throw new ArgumentException(L.T("error.launchMode"));StartupRegistration.Apply((StartupMode)mode,args[2]);return 0;}
                catch(Exception error){AppLog.Write(error.ToString());MessageBox.Show(error.Message,L.T("dialog.startupTitle"),MessageBoxButtons.OK,MessageBoxIcon.Information);return 1;}
            }
            bool startup=Array.IndexOf(args,"--startup")>=0;
            bool background=Array.IndexOf(args,"--background")>=0;
            using(var gate=new InstanceGate(@"Local\Switch2XInputTray.01"))
            {
                if(!gate.Enter(Array.IndexOf(args,"--wait-for-exit")>=0?15000:0))
                {
                    if(!startup&&!background&&!Native.PostMessage(new IntPtr(0xffff),CommandWindow.ShowMessage,IntPtr.Zero,IntPtr.Zero))
                        MessageBox.Show(L.T("error.alreadyElevated"),"Switch2XInput");
                    return 0;
                }
                try
                {
                    // Persist detection only in the instance that owns the
                    // bridge; duplicate launchers and the startup helper do not save.
                    SettingsStore.SaveDetectedLanguage(launchSettings,detectedLanguage);
                    bool show=Array.IndexOf(args,"--settings")>=0||(!background&&(!startup||!launchSettings.StartupInTray));
                    Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs error){AppLog.Write(error.Exception.ToString());MessageBox.Show(error.Exception.Message,"Switch2XInput");Application.Exit();};
                    using(var context=new TrayContext(show,launchSettings))Application.Run(context);return 0;
                }
                catch(Exception error){AppLog.Write(error.ToString());MessageBox.Show(error.Message,"Switch2XInput",MessageBoxButtons.OK,MessageBoxIcon.Information);return 1;}
            }
        }
    }

}
