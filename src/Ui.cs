using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Switch2XInput
{
    internal sealed class SettingsForm : Forms.Form
    {
        internal bool AllowClose;
        private SettingsView view;
        private readonly TrayContext context;
        private readonly System.Windows.Forms.Integration.ElementHost host;
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        internal SettingsForm(TrayContext context)
        {
            this.context=context; Text = "Switch2XInput"; AutoScaleMode = Forms.AutoScaleMode.Dpi;
            ClientSize = new System.Drawing.Size(1180,850); MinimumSize = new System.Drawing.Size(1080,760);
            StartPosition = Forms.FormStartPosition.CenterScreen; BackColor = System.Drawing.Color.FromArgb(16,18,24);
            using (var icon = IconFactory.Create(System.Drawing.Color.FromArgb(193,174,255))) Icon = (System.Drawing.Icon)icon.Clone();
            view = new SettingsView(this,context);
            host=new System.Windows.Forms.Integration.ElementHost { Dock = Forms.DockStyle.Fill, Child = view.Root };Controls.Add(host);
            FormClosing += delegate(object sender,Forms.FormClosingEventArgs args) {
                if (!AllowClose && args.CloseReason == Forms.CloseReason.UserClosing) { args.Cancel = true; Hide(); }
            };
        }
        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            try { int dark=1; DwmSetWindowAttribute(Handle,20,ref dark,4); } catch (DllNotFoundException) { }
        }
        internal void SetSettings(AppSettings settings,StartupMode? mode,string warning) { view.SetSettings(settings,mode,warning); }
        internal StartupMode? SelectedStartupMode {get{return view.SelectedStartupMode;}}
        internal AppSettings GetSettings(){return view.GetSettings();}
        internal void Activity(string message){view.Activity(message);}
        internal void RebuildLanguage(AppSettings settings,StartupMode? mode,string warning)
        {
            string selected=view.EditingPath;
            int page=view.CurrentPage;double offset=view.Find<ScrollViewer>("PageScroll").VerticalOffset;
            view=new SettingsView(this,context);host.Child=view.Root;view.SetSettings(settings,mode,warning);view.SelectProfile(selected);view.SelectPage(page);
            var updated=view;updated.Root.Dispatcher.BeginInvoke(new Action(delegate{updated.Find<ScrollViewer>("PageScroll").ScrollToVerticalOffset(offset);}));
        }
        internal void UpdateState(BridgeSnapshot state,bool running,bool busy) { view.UpdateState(state,running,busy); }
        internal void ShowSteamPage(){view.ShowSteamPage();}
        internal void UpdateSteamState(CompatibilityStatus state,SteamClientState client,bool busy,string notice){view.UpdateSteamState(state,client,busy,notice);}
        internal void Saved() { view.Activity(L.T("notice.saved")); }
        internal void SetExiting() { Enabled=false; view.Activity(L.T("status.exiting")); }
    }

    internal sealed partial class SettingsView
    {
        internal readonly UserControl Root;
        private readonly SettingsForm form;
        private readonly TrayContext context;
        internal readonly BindingEditorView Gl,Gr;
        private readonly PadPreview preview;
        private bool steamEnabled;
        internal T Find<T>(string name) where T : FrameworkElement { return (T)Root.FindName(name); }
        private TextBlock Text(string name) { return Find<TextBlock>(name); }
        private Button Button(string name) { return Find<Button>(name); }
        internal SettingsView(SettingsForm owner,TrayContext tray)
        {
            form=owner; context=tray;
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Switch2XInput.View.xaml")) Root=(UserControl)XamlReader.Load(stream);
            L.ApplyResources(Root.Resources);
            Gl=new BindingEditorView("GL",form); Gr=new BindingEditorView("GR",form);
            Find<ContentControl>("GlEditor").Content=Gl.Root; Find<ContentControl>("GrEditor").Content=Gr.Root;
            preview=new PadPreview(); Find<ContentControl>("ControllerPreview").Content=preview;
            Find<ComboBox>("Layout").Items.Add(L.T("layout.position"));
            Find<ComboBox>("Layout").Items.Add(L.T("layout.labels"));
            WireProfiles();
            Find<ComboBox>("StartupMode").ItemsSource=new[] {L.T("startup.off"),L.T("startup.normal"),L.T("startup.admin")};
            Find<ComboBox>("Language").ItemsSource=L.Choices;
            System.Windows.Automation.AutomationProperties.SetName(Find<ComboBox>("Language"),L.T("language.title"));
            Button("ReloadLanguages").Click+=async delegate {if(context!=null)await context.ReloadLanguagesAsync();};
            Button("OpenLanguageFolder").Click+=async delegate {
                try {await System.Threading.Tasks.Task.Run(delegate{SteamClient.LaunchThroughDesktop(L.DirectoryPath,"");});}
                catch(Exception error){if(form!=null)Forms.MessageBox.Show(form,error.Message,"Switch2XInput");}
            };
            Find<ComboBox>("StartupMode").SelectionChanged+=delegate { UpdateStartupDescription(); };
            Find<Slider>("Deadzone").ValueChanged+=delegate { Text("DeadzoneValue").Text=((int)Find<Slider>("Deadzone").Value)+"%"; };
            Button("ControllerTab").Click+=delegate { ShowPage(false); };
            Button("StartupTab").Click+=delegate { ShowPage(true); };
            Button("SteamTab").Click+=delegate { ShowSteamPage(); };
            Button("SteamCompatibilityButton").Click+=async delegate {if(context!=null)await context.SetSteamCompatibilityAsync(!steamEnabled);};
            Button("RestartSteamButton").Click+=async delegate {if(context!=null)await context.RestartSteamAsync();};
            Text("HidHideApplicationPath").Text=Forms.Application.ExecutablePath;
            Button("CopyApplicationPath").Click+=delegate {
                try{Forms.Clipboard.SetText(Forms.Application.ExecutablePath);Activity(L.T("notice.pathCopied"));}
                catch(Exception error){if(form!=null)Forms.MessageBox.Show(form,error.Message,"Switch2XInput");}
            };
            Button("HideButton").Click+=delegate { if(form!=null)form.Hide(); };
            Button("ToggleButton").Click+=async delegate { if(context!=null)await context.ToggleAsync(); };
            Button("QuitButton").Click+=async delegate { if(context!=null)await context.ExitAsync(); };
            Button("PrivilegeButton").Click+=async delegate { if(context!=null)await context.RestartElevatedAsync(); };
            Button("NumLockButton").Click+=delegate {
                try { AppPrivileges.SetNumLock(!AppPrivileges.NumLock); }
                catch(Exception error) { if(form!=null)Forms.MessageBox.Show(form,error.Message,"Switch2XInput"); }
            };
            Button("TestKeysButton").Click+=delegate {
                if(context!=null && !context.HasSavedProfile(EditingPath)){Activity(L.T("profile.saveFirst"));return;}
                using(var test=new KeyboardTestForm())
                {
                    if(EditingPath!=null)test.Text+=" · "+Path.GetFileName(EditingPath);
                    try { ForegroundApp.SetTestWindow(test.Handle,EditingPath);test.ShowDialog(form); }
                    finally { ForegroundApp.SetTestWindow(IntPtr.Zero,null); }
                }
            };
            Button("SaveButton").Click+=async delegate {
                if(context==null)return;
                try { await context.ApplyAsync(GetSettings(),SelectedStartupMode); }
                catch(Exception error) { Forms.MessageBox.Show(form,error.Message,"Switch2XInput"); }
            };
            Text("PrivilegeStatus").Text=AppPrivileges.Elevated?L.T("privilege.adminTray"):L.T("privilege.normalTray");
            if(AppPrivileges.Elevated)Button("PrivilegeButton").Content=L.T("privilege.alreadyAdmin");
            ShowPage(false);
        }
        internal StartupMode? SelectedStartupMode { get { int index=Find<ComboBox>("StartupMode").SelectedIndex;return index<0?(StartupMode?)null:(StartupMode)index; } }
        internal void ShowPage(bool startup){SelectPage(startup?2:0);}
        internal void ShowSteamPage(){SelectPage(1);}
        internal int CurrentPage {get;private set;}
        internal void SelectPage(int page)
        {
            CurrentPage=page;
            Find<Border>("ProfileBar").Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("ControllerPage").Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("SteamPage").Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("StartupPage").Visibility=page==2?Visibility.Visible:Visibility.Collapsed;
            Text("PageTitle").Text=page==1?L.T("page.steamTitle"):page==2?L.T("page.startupTitle"):L.T("page.controllerTitle");
            Text("PageSubtitle").Text=page==1?L.T("page.steamSubtitle"):page==2?L.T("page.startupSubtitle"):L.T("page.controllerSubtitle");
            Button("ControllerTab").Background=Brush(page==0?"#39324C":"#252936");
            Button("SteamTab").Background=Brush(page==1?"#39324C":"#252936");
            Button("StartupTab").Background=Brush(page==2?"#39324C":"#252936");
            Button("SaveButton").Visibility=page==1?Visibility.Collapsed:Visibility.Visible;
            Text("Activity").Text=page==1?L.T("notice.immediateSave"):L.T("notice.savePrompt");
            Find<ScrollViewer>("PageScroll").ScrollToTop();
        }
        internal void UpdateSteamState(CompatibilityStatus state,SteamClientState client,bool busy,string notice)
        {
            steamEnabled=state.Enabled;
            Text("SteamCompatibilityStatus").Text=state.Available?(state.Enabled?L.T("state.enabled"):L.T("state.disabled")):L.T("state.unavailable");
            Text("SteamCompatibilityStatus").Foreground=Brush(state.Available&&state.Enabled?"#8FD8AD":"#F1C780");
            Text("SteamClientStatus").Text=client.RestartRequired?L.T("steam.restartRequired"):client.Running?L.T("steam.running"):L.T("steam.stopped");
            Text("SteamClientStatus").Foreground=Brush(client.RestartRequired?"#F1C780":"#A2ADC2");
            Text("SteamCompatibilityMessage").Text=state.Message;
            Button("SteamCompatibilityButton").Content=state.Enabled?L.T("steam.disable"):L.T("steam.enable");
            Button("SteamCompatibilityButton").Style=(Style)Root.FindResource(state.Enabled?(object)typeof(Button):"Primary");
            Button("SteamCompatibilityButton").IsEnabled=state.Available&&state.CanChange&&!busy;
            Button("RestartSteamButton").Content=client.Running?L.T("steam.restart"):L.T("steam.start");
            Button("RestartSteamButton").IsEnabled=!busy&&client.Executable!=null&&client.Message.Length==0;
            Text("SteamNotice").Text=notice.Length>0?notice:client.Message.Length>0?client.Message:client.Executable==null?L.T("steam.notInstalled"):L.T("steam.applyHint");
        }
        internal static SolidColorBrush Brush(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
        internal void SetSettings(AppSettings settings,StartupMode? mode,string warning)
        {
            string selected=EditingPath;
            draft=settings.Copy();
            RefreshChoices(selected);
            var languages=Find<ComboBox>("Language");languages.SelectedIndex=-1;
            foreach(LanguageChoice choice in languages.Items)if(string.Equals(choice.Code,settings.Language,StringComparison.OrdinalIgnoreCase))languages.SelectedItem=choice;
            if(languages.SelectedIndex<0){foreach(LanguageChoice choice in languages.Items)if(choice.Code=="en-US")languages.SelectedItem=choice;Activity(L.T("language.fallback",settings.Language));}
            Find<CheckBox>("AutoConvert").IsChecked=settings.StartConversionOnLaunch;
            Find<CheckBox>("StartupInTray").IsChecked=settings.StartupInTray;
            Find<ComboBox>("StartupMode").SelectedIndex=mode.HasValue?(int)mode.Value:-1;
            Text("StartupWarning").Text=warning;
        }
        internal AppSettings GetSettings()
        {
            StoreMapping();
            draft.Language=((LanguageChoice)Find<ComboBox>("Language").SelectedItem).Code;
            draft.StartConversionOnLaunch=Find<CheckBox>("AutoConvert").IsChecked==true;
            draft.StartupInTray=Find<CheckBox>("StartupInTray").IsChecked==true;
            draft.Validate();
            return draft.Copy();
        }
        private void UpdateStartupDescription()
        {
            switch(SelectedStartupMode) {
                case StartupMode.Normal: Text("StartupDescription").Text=L.T("startup.normalHelp");break;
                case StartupMode.Administrator: Text("StartupDescription").Text=L.T("startup.adminHelp");break;
                default: Text("StartupDescription").Text=L.T("startup.offHelp");break;
            }
        }
        internal void Activity(string message) { Text("Activity").Text=message; }
        internal void UpdateState(BridgeSnapshot state,bool running,bool busy)
        {
            var r=state.Report;
            Text("DeviceStatus").Text=state.Connected?L.T("device.connected"):running?L.T("device.waiting"):L.T("device.stopped");
            Text("DeviceStatus").Foreground=Brush(state.Connected?"#8FD8AD":"#F1C780");
            Text("RuntimeStatus").Text="● "+state.Status;
            Text("ReportCount").Text=state.Connected?L.T("input.reports",state.Reports):"USB / XINPUT";
            Text("Buttons").Text=state.Connected?Protocol.ButtonNames(r.Buttons):L.T("input.waitingButtons");
            Text("Sticks").Text=L.T("input.sticks",r.LeftX,r.LeftY,r.RightX,r.RightY);
            Text("Triggers").Text=L.T("input.triggers",r.LeftTrigger,r.RightTrigger);
            Text("BackState").Text=L.T("input.backState",(state.BackButtons&2)!=0?L.T("input.pressed"):"—",(state.BackButtons&1)!=0?L.T("input.pressed"):"—");
            Text("Calibration").Text=state.Calibration.Length>0?state.Calibration:L.T("device.usbInfo");
            Gl.Pressed=(state.BackButtons&2)!=0; Gr.Pressed=(state.BackButtons&1)!=0;
            preview.SetReport(state.Physical,state.Connected,true);
            string active=state.ProfilePath==null?L.T("profile.default"):Path.GetFileName(state.ProfilePath);
            Text("ActiveProfile").Text=state.Connected?L.T("profile.active",active):"";
            Text("ActiveProfile").ToolTip=state.ProfilePath;
            Find<StackPanel>("ControllerPage").IsEnabled=!busy;
            Find<Border>("ProfileBar").IsEnabled=!busy;
            Button("ToggleButton").Content=running?L.T("action.pause"):L.T("action.resume");
            foreach(string name in new[]{"ToggleButton","SaveButton","NumLockButton","QuitButton","ReloadLanguages","OpenLanguageFolder"})Button(name).IsEnabled=!busy;
            Button("PrivilegeButton").IsEnabled=!busy&&!AppPrivileges.Elevated;
            Find<ComboBox>("StartupMode").IsEnabled=!busy;Find<ComboBox>("Language").IsEnabled=!busy;
            Button("NumLockButton").Content=L.T("input.numlock",AppPrivileges.NumLock?L.T("state.on"):L.T("state.off"));
            Button("SaveButton").Content=busy?L.T("state.busy"):L.T("action.save");
        }
    }

    internal sealed class GamepadButtonsView : StackPanel
    {
        private readonly Dictionary<string,ToggleButton> buttons=new Dictionary<string,ToggleButton>();
        private readonly List<string> selected=new List<string>();
        private readonly TextBlock summary=new TextBlock{FontSize=12,TextWrapping=TextWrapping.Wrap,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        private readonly Button clear=new Button{Content=L.T("binding.clear"),FontSize=11,Padding=new Thickness(9,4,9,4)};
        internal string[] Selected { get { return selected.ToArray(); } }
        internal GamepadButtonsView(string side)
        {
            var bar=new DockPanel{Margin=new Thickness(0,0,0,5)};
            DockPanel.SetDock(clear,Dock.Right);
            bar.Children.Add(clear);bar.Children.Add(summary);Children.Add(bar);
            clear.Click+=delegate{SetButtons(null,null);};
            System.Windows.Automation.AutomationProperties.SetName(clear,side+" "+L.T("binding.clear"));
            foreach(var group in new[]{new[]{"A","B","X","Y"},new[]{"LB","RB","LT","RT"},
                new[]{"Back","Start","LS","RS","Home"},new[]{"↑","↓","←","→"}})
            {
                var row=new UniformGrid{Rows=1,Margin=new Thickness(-3,0,-3,0)};
                foreach(string label in group)
                {
                    var tile=new ToggleButton{Content=label,FontSize=12};
                    tile.SetResourceReference(StyleProperty,"PadToggle");
                    System.Windows.Automation.AutomationProperties.SetName(tile,side+" "+label);
                    tile.Checked+=delegate{selected.Add(label);RefreshSummary();};
                    tile.Unchecked+=delegate{selected.Remove(label);RefreshSummary();};
                    row.Children.Add(tile);buttons.Add(label,tile);
                }
                Children.Add(row);
            }
            RefreshSummary();
        }
        internal void SetButtons(string first,string[] others)
        {
            foreach(var button in buttons.Values)button.IsChecked=false;
            if(first!=null)buttons[first].IsChecked=true;
            if(others!=null)foreach(string name in others)buttons[name].IsChecked=true;
        }
        private void RefreshSummary()
        {
            clear.IsEnabled=selected.Count>0;
            summary.Text=selected.Count==0 ? L.T("binding.emptyButtons") : string.Join(" + ",selected);
            summary.Foreground=SettingsView.Brush(selected.Count==0?"#A1ACC1":"#D2C4F7");
        }
    }

    internal sealed class BindingEditorView
    {
        internal readonly StackPanel Root=new StackPanel();
        private readonly ComboBox kind=new ComboBox(),target=new ComboBox();
        // A separate editor choice keeps existing single-button mappings intact.
        private const int Multiple=3;
        internal readonly GamepadButtonsView Multi;
        private readonly CheckBox ctrl=new CheckBox{Content="Ctrl"},shift=new CheckBox{Content="Shift"},alt=new CheckBox{Content="Alt"};
        private readonly Button capture=new Button{Content=L.T("binding.capture"),Padding=new Thickness(12,7,12,7)};
        private readonly StackPanel modifiers=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,2,0,0)};
        private readonly TextBlock indicator=new TextBlock{FontSize=10,HorizontalAlignment=HorizontalAlignment.Right,Foreground=SettingsView.Brush("#7E899F")};
        internal BindingEditorView(string name,Forms.Form owner)
        {
            var header=new Grid{Margin=new Thickness(0,0,0,14)};
            header.Children.Add(new TextBlock{Text=name,FontSize=21,FontWeight=FontWeights.SemiBold,Foreground=SettingsView.Brush("#D2C4F7")});
            indicator.Text=name=="GL"?L.T("binding.leftBack"):L.T("binding.rightBack");header.Children.Add(indicator);Root.Children.Add(header);
            kind.ItemsSource=new[]{L.T("binding.none"),L.T("binding.gamepad"),L.T("binding.keyboard"),L.T("binding.multi")};
            kind.Margin=new Thickness(0,0,0,8); target.Margin=new Thickness(0,0,0,8);
            System.Windows.Automation.AutomationProperties.SetName(kind,name+L.T("accessibility.kindSuffix"));
            System.Windows.Automation.AutomationProperties.SetName(target,name+L.T("accessibility.targetSuffix"));
            Root.Children.Add(kind);Root.Children.Add(target);
            Multi=new GamepadButtonsView(name);Root.Children.Add(Multi);
            foreach(var box in new[]{ctrl,shift,alt}){box.Margin=new Thickness(0,4,16,8);modifiers.Children.Add(box);}
            Root.Children.Add(modifiers);Root.Children.Add(capture);
            kind.SelectionChanged+=delegate{Populate();};kind.SelectedIndex=0;
            capture.Click+=delegate{
                using(var dialog=new CaptureKeyForm())if(dialog.ShowDialog(owner)==Forms.DialogResult.OK){SelectKey(dialog.KeyCode);ctrl.IsChecked=(dialog.Modifiers&1)!=0;shift.IsChecked=(dialog.Modifiers&2)!=0;alt.IsChecked=(dialog.Modifiers&4)!=0;}
            };
        }
        internal bool Pressed { set { indicator.Text=value?L.T("input.pressedBadge"):L.T("binding.back");indicator.Foreground=SettingsView.Brush(value?"#C1AEFF":"#7E899F"); } }
        private void Populate()
        {
            bool multi=kind.SelectedIndex==Multiple;
            bool keyboard=kind.SelectedIndex==(int)BindingKind.Keyboard;
            string previous=target.SelectedItem as string;
            if(multi && previous!=null)Multi.SetButtons(previous,null);
            target.Items.Clear();
            if(kind.SelectedIndex==(int)BindingKind.Gamepad)foreach(string button in BindingCatalog.PadTargets)target.Items.Add(button);
            if(keyboard)foreach(int code in BindingCatalog.CommonKeys())target.Items.Add(new KeyChoice(code));
            Multi.Visibility=multi?Visibility.Visible:Visibility.Collapsed;
            target.Visibility=multi?Visibility.Collapsed:Visibility.Visible;
            target.IsEnabled=kind.SelectedIndex!=0;capture.Visibility=modifiers.Visibility=keyboard?Visibility.Visible:Visibility.Collapsed;
            if(target.Items.Count>0)target.SelectedIndex=0;
            if(kind.SelectedIndex==(int)BindingKind.Gamepad && Multi.Selected.Length>0) target.SelectedItem=Multi.Selected[0];
        }
        private void SelectKey(int key)
        {
            for(int i=0;i<target.Items.Count;i++)if(((KeyChoice)target.Items[i]).Code==key){target.SelectedIndex=i;return;}
            target.Items.Add(new KeyChoice(key));target.SelectedIndex=target.Items.Count-1;
        }
        internal void SetBinding(ButtonBinding binding)
        {
            bool multi=binding.Kind==BindingKind.Gamepad && binding.AdditionalButtons!=null;
            kind.SelectedIndex=multi?Multiple:(int)binding.Kind;
            Multi.SetButtons(multi?binding.GamepadButton:null,binding.AdditionalButtons);
            if(binding.Kind==BindingKind.Keyboard)SelectKey(binding.KeyCode);
            if(binding.Kind==BindingKind.Gamepad && !multi)target.SelectedItem=binding.GamepadButton;
            ctrl.IsChecked=(binding.Modifiers&1)!=0;shift.IsChecked=(binding.Modifiers&2)!=0;alt.IsChecked=(binding.Modifiers&4)!=0;
        }
        internal ButtonBinding GetBinding()
        {
            var result=new ButtonBinding();
            if(kind.SelectedIndex==Multiple)
            {
                var buttons=Multi.Selected;
                if(buttons.Length==0)return result;
                result.Kind=BindingKind.Gamepad;
                result.GamepadButton=buttons[0];result.AdditionalButtons=buttons.Skip(1).ToArray();
            }
            else
            {
                result.Kind=(BindingKind)Math.Max(0,kind.SelectedIndex);
                if(result.Kind==BindingKind.Gamepad)result.GamepadButton=(string)target.SelectedItem;
            }
            if(result.Kind==BindingKind.Keyboard){result.KeyCode=((KeyChoice)target.SelectedItem).Code;result.Modifiers=(ctrl.IsChecked==true?1:0)|(shift.IsChecked==true?2:0)|(alt.IsChecked==true?4:0);}
            result.Validate();return result;
        }
    }

    // Original vector artwork: no photograph, manufacturer name, or logo asset.
    internal sealed class PadPreview : FrameworkElement
    {
        internal const double CanvasWidth=450,CanvasHeight=330;
        private GamepadReport report;
        private bool connected,matchLabels=true;
        internal static readonly Geometry Body=Geometry.Parse("M 113,28 C 76,30 62,41 51,70 C 38,104 31,153 25,207 C 18,251 23,285 42,303 C 54,316 68,318 83,308 C 102,296 113,263 126,239 C 131,229 136,225 150,225 L 300,225 C 314,225 319,229 324,239 C 337,263 348,296 367,308 C 382,318 396,316 408,303 C 427,285 432,251 425,207 C 419,153 412,104 399,70 C 388,41 374,30 337,28 C 278,24 172,24 113,28 Z");
        private static readonly Geometry Panel=Geometry.Parse("M 109,32 C 82,34 67,45 59,69 C 50,95 53,136 67,169 C 81,201 103,217 137,218 L 313,218 C 347,217 369,201 383,169 C 397,136 400,95 391,69 C 383,45 368,34 341,32 C 277,26 173,26 109,32 Z");
        private static readonly Geometry Dpad=Geometry.Parse("M 162,134 L 180,134 Q 183,134 183,137 L 183,153 L 199,153 Q 202,153 202,156 L 202,174 Q 202,177 199,177 L 183,177 L 183,193 Q 183,196 180,196 L 162,196 Q 159,196 159,193 L 159,177 L 143,177 Q 140,177 140,174 L 140,156 Q 140,153 143,153 L 159,153 L 159,137 Q 159,134 162,134 Z");
        internal void SetReport(GamepadReport value,bool active,bool labels)
        {report=value;connected=active;matchLabels=labels;InvalidateVisual();}
        private static Pen Line(string color,double width){return new Pen(SettingsView.Brush(color),width);}
        private static Color ColorOf(string value){return (Color)ColorConverter.ConvertFromString(value);}
        private static Brush Gradient(string top,string bottom)
        {
            var brush=new LinearGradientBrush(ColorOf(top),ColorOf(bottom),new Point(0,0),new Point(0,1));brush.Freeze();return brush;
        }
        // Labels describe the physical controller in either XInput mapping mode.
        internal static ushort FaceMask(char label,bool labels)
        {
            switch(label){
                case 'A':return (ushort)(labels?0x1000:0x2000);
                case 'B':return (ushort)(labels?0x2000:0x1000);
                case 'X':return (ushort)(labels?0x4000:0x8000);
                case 'Y':return (ushort)(labels?0x8000:0x4000);
                default:throw new ArgumentException("Unknown face button");
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double scale=Math.Min(ActualWidth/CanvasWidth,ActualHeight/CanvasHeight);if(scale<=0)return;
            dc.PushTransform(new TranslateTransform((ActualWidth-CanvasWidth*scale)/2,(ActualHeight-CanvasHeight*scale)/2));
            dc.PushTransform(new ScaleTransform(scale,scale));dc.PushOpacity(connected?1:.8);
            Shoulder(dc,false,report.LeftTrigger>0);Shoulder(dc,true,report.RightTrigger>0);
            dc.PushTransform(new TranslateTransform(0,3));dc.DrawGeometry(SettingsView.Brush("#48000000"),null,Body);dc.Pop();
            dc.DrawGeometry(Gradient("#454D52","#252C30"),Line("#6A7379",1.1),Body);
            dc.PushClip(Body);
            var grip=new RadialGradientBrush(Color.FromArgb(92,8,12,15),Colors.Transparent);
            dc.DrawEllipse(grip,null,new Point(66,187),70,141);dc.DrawEllipse(grip,null,new Point(384,187),70,141);
            dc.Pop();
            dc.DrawGeometry(Gradient("#3D4449","#282E32"),Line("#181D20",1.2),Panel);
            dc.DrawGeometry(null,Line("#657077",.8),Geometry.Parse("M 87,43 C 142,27 308,27 363,43"));
            Bumper(dc,false,(report.Buttons&0x100)!=0);Bumper(dc,true,(report.Buttons&0x200)!=0);
            Stick(dc,119,106,report.LeftX,report.LeftY,(report.Buttons&0x40)!=0,39);
            Stick(dc,282,164,report.RightX,report.RightY,(report.Buttons&0x80)!=0,40);
            DirectionPad(dc);
            Face(dc,339,77,'X');Face(dc,373,107,'A');Face(dc,339,137,'B');Face(dc,305,107,'Y');
            SystemButton(dc,181,74,false,(report.Buttons&0x20)!=0);
            SystemButton(dc,281,74,true,(report.Buttons&0x10)!=0);
            SmallSquare(dc,206,106,false);SmallSquare(dc,231,198,true);
            bool home=(report.Buttons&0x400)!=0;
            dc.DrawEllipse(home?Gradient("#D0BDF5","#9D80D9"):Gradient("#424A4F","#262D31"),Line("#101517",1.3),new Point(256,106),10,10);
            dc.DrawGeometry(null,Line(home?"#241B32":"#9CA5AA",1.3),Geometry.Parse("M 251,106 L 256,102 L 261,106 M 253,105 L 253,110 L 259,110 L 259,105 M 256,107 L 256,110"));
            dc.Pop();dc.Pop();dc.Pop();
        }
        private void Shoulder(DrawingContext dc,bool right,bool active)
        {
            if(right)dc.PushTransform(new MatrixTransform(-1,0,0,1,450,0));
            var cap=Geometry.Parse("M 63,56 C 67,34 88,22 131,18 L 148,18 C 158,19 166,24 174,30 L 170,45 Z");
            dc.DrawGeometry(active?Gradient("#DDCCFF","#AD8EEA"):Gradient("#CAD0D3","#8A949A"),Line(active?"#E7DAFF":"#A4ADB2",.8),cap);
            if(right)dc.Pop();
            Label(dc,right?331:119,23,right?"R":"L",8,active?"#352348":"#596269");
        }
        private static void Bumper(DrawingContext dc,bool right,bool active)
        {
            var shape=Geometry.Parse(right?"M 280,30 C 303,28 333,29 355,33":"M 95,33 C 117,29 147,28 170,30");
            dc.DrawGeometry(null,Line(active?"#D0B8FF":"#7F898F",active?3:1),shape);
        }
        private static void Stick(DrawingContext dc,double x,double y,short sx,short sy,bool pressed,double radius)
        {
            dc.DrawEllipse(SettingsView.Brush("#4A090D10"),null,new Point(x,y+3),radius+2,radius+2);
            dc.DrawEllipse(Gradient("#59636A","#1B2226"),Line("#151B1F",1.7),new Point(x,y),radius,radius);
            dc.DrawEllipse(Gradient("#343E45","#151C21"),Line("#68737B",1),new Point(x,y),radius-6,radius-6);
            dc.DrawEllipse(SettingsView.Brush("#141B20"),Line("#0E1418",1.2),new Point(x,y),radius-10,radius-10);
            var center=new Point(x+sx/32768.0*9,y-sy/32768.0*9);
            dc.DrawEllipse(pressed?Gradient("#C7B1ED","#8F70C4"):Gradient("#5C676E","#303A40"),Line(pressed?"#E8D9FF":"#879299",1.5),center,26,26);
            dc.DrawEllipse(pressed?Gradient("#AE92DF","#8262B6"):Gradient("#485259","#333D43"),Line(pressed?"#715591":"#232D34",1.7),center,20,20);
        }
        private void DirectionPad(DrawingContext dc)
        {
            dc.DrawGeometry(Gradient("#20282D","#10171B"),Line("#0B1013",2.4),Dpad);
            dc.PushClip(Dpad);
            var areas=new[]{new Rect(160,135,22,28),new Rect(160,168,22,28),new Rect(141,154,28,22),new Rect(174,154,28,22)};
            for(int i=0;i<areas.Length;i++)if((report.Buttons&(1<<i))!=0)dc.DrawRectangle(Gradient("#C6ADEE","#9B7BCC"),null,areas[i]);
            dc.Pop();
            dc.DrawGeometry(null,Line("#59646B",.9),Geometry.Parse("M 162,137 L 180,137 L 180,156 L 199,156 M 143,175 L 162,175 L 162,193"));
            string[] arrows={"M 168,146 L 171,141 L 174,146 Z","M 168,184 L 174,184 L 171,189 Z","M 152,162 L 147,165 L 152,168 Z","M 190,162 L 195,165 L 190,168 Z"};
            for(int i=0;i<arrows.Length;i++)dc.DrawGeometry(SettingsView.Brush((report.Buttons&(1<<i))!=0?"#30203E":"#9DA6AB"),null,Geometry.Parse(arrows[i]));
        }
        private void Face(DrawingContext dc,double x,double y,char label)
        {
            bool active=(report.Buttons&FaceMask(label,matchLabels))!=0;
            dc.DrawEllipse(SettingsView.Brush("#65080D10"),null,new Point(x,y+2),19,19);
            dc.DrawEllipse(active?Gradient("#D0BAF2","#9D7BD2"):Gradient("#4A5359","#2D363C"),Line(active?"#E4D3FD":"#10171B",1.5),new Point(x,y),18,18);
            Label(dc,x,y,label.ToString(),14,active?"#291B3A":"#D0D5D8");
        }
        private static void SystemButton(DrawingContext dc,double x,double y,bool plus,bool active)
        {
            dc.DrawEllipse(active?Gradient("#C8B0F1","#9D7AD2"):Gradient("#414B51","#293239"),Line("#10171B",1.5),new Point(x,y),10,10);
            var pen=Line(active?"#281A38":"#B0B9BE",1.3);
            dc.DrawLine(pen,new Point(x-4.5,y),new Point(x+4.5,y));
            if(plus)dc.DrawLine(pen,new Point(x,y-4.5),new Point(x,y+4.5));
        }
        private void SmallSquare(DrawingContext dc,double x,double y,bool chat)
        {
            dc.DrawRoundedRectangle(Gradient("#38434A","#252F36"),Line("#10171B",1.2),new Rect(x-9,y-9,18,18),2.5,2.5);
            if(chat)Label(dc,x,y,"C",10,"#919DA4");
            else dc.DrawEllipse(null,Line("#77858E",1),new Point(x,y),5,5);
        }
        private void Label(DrawingContext dc,double x,double y,string label,double size,string color)
        {
            var text=new FormattedText(label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,SettingsView.Brush(color),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text,new Point(x-text.Width/2,y-text.Height/2));
        }
    }

}
