using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Switch2XInput
{
    internal static class UiTests
    {
        private static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        internal static void Run(string destination)
        {
            foreach(string code in new[]{"ja-JP","en-US"}){
                L.Initialize(code);RunLanguage(Path.Combine(destination,code));
            }
            L.Initialize("ja-JP");
        }
        private static void RunLanguage(string destination)
        {
            Directory.CreateDirectory(destination);
            var view=new SettingsView(null,null);
            var settings=new AppSettings{Language=L.Code,MatchLabels=true,GlBinding=new ButtonBinding{Kind=BindingKind.Keyboard,KeyCode=112,Modifiers=1},GrBinding=new ButtonBinding{Kind=BindingKind.Keyboard,KeyCode=113,Modifiers=1}};
            view.SetSettings(settings,StartupMode.Administrator,"");
            var copy=view.GetSettings();
            Check(copy.GlBinding.KeyCode==112&&copy.GlBinding.Modifiers==1&&copy.GrBinding.KeyCode==113,"WPF chord round trip");
            Check(copy.MatchLabels&&copy.DeadzonePercent==8&&copy.StartupInTray&&view.SelectedStartupMode==StartupMode.Administrator,"WPF settings round trip");
            Check(copy.Language==L.Code&&view.Find<ComboBox>("Language").Items.Count>=2,"Language selection round trip");
            Check(view.Find<Button>("SaveButton").Content.ToString()==L.T("action.save"),"XAML translation resource");
            foreach(var mode in new[]{StartupMode.Off,StartupMode.Normal,StartupMode.Administrator}){
                view.Find<ComboBox>("StartupMode").SelectedIndex=(int)mode;Check(view.SelectedStartupMode==mode,"Mode selection");
            }
            foreach(BindingKind kind in Enum.GetValues(typeof(BindingKind))){
                var binding=new ButtonBinding{Kind=kind,GamepadButton="RT",KeyCode=0x73,Modifiers=7};view.Gl.SetBinding(binding);
                var result=view.Gl.GetBinding();Check(result.Kind==kind,"Binding kind");
                if(kind==BindingKind.Gamepad)Check(result.GamepadButton=="RT","Pad target");
                if(kind==BindingKind.Keyboard)Check(result.KeyCode==0x73&&result.Modifiers==7,"Chord target");
            }
            view.SetSettings(settings,StartupMode.Administrator,"");
            view.UpdateState(new BridgeSnapshot(L.T("status.waitingController"),false,new GamepadReport(),0,""),true,false);
            Render(view,1180,850,1,Path.Combine(destination,"controller.png"));
            Render(view,1080,760,1.5,Path.Combine(destination,"controller-150pct.png"));
            view.ShowPage(true);Check(view.Find<StackPanel>("ControllerPage").Visibility==Visibility.Collapsed,"Page navigation");
            Render(view,1180,850,1,Path.Combine(destination,"startup.png"));
            view.SetSettings(settings,null,"登録状態を確認できません。モードを選択して保存し直せます。");
            Check(!view.SelectedStartupMode.HasValue,"Unknown registration must not appear off");
            Render(view,1080,760,1.5,Path.Combine(destination,"startup-150pct.png"));
            view.ShowSteamPage();
            var steamClient=new SteamClientState{Executable=@"C:\Program Files (x86)\Steam\steam.exe",Running=true};
            view.UpdateSteamState(new CompatibilityStatus{Available=true,Enabled=true,CanChange=true},steamClient,false,"");
            Check(view.Find<StackPanel>("SteamPage").Visibility==Visibility.Visible&&view.Find<StackPanel>("StartupPage").Visibility==Visibility.Collapsed,"Steam page navigation");
            Check(view.Find<Button>("SaveButton").Visibility==Visibility.Collapsed&&view.Find<Button>("SteamCompatibilityButton").IsEnabled,"Immediate Steam setting action");
            Render(view,1180,850,1,Path.Combine(destination,"steam.png"));
            view.Gl.SetBinding(new ButtonBinding{Kind=BindingKind.Keyboard,KeyCode=0x74,Modifiers=3});
            steamClient.RestartRequired=true;
            view.UpdateSteamState(new CompatibilityStatus{Available=true,Enabled=false,CanChange=true},steamClient,false,"併用設定を変更しました。Steamを再起動すると反映されます。");
            Check(view.GetSettings().GlBinding.KeyCode==0x74&&view.GetSettings().GlBinding.Modifiers==3,"Steam refresh preserves unsaved controller changes");
            Render(view,1080,760,1.5,Path.Combine(destination,"steam-150pct.png"));
            view.UpdateSteamState(new CompatibilityStatus{Available=true,Enabled=true,CanChange=false,Message="Windows全体の除外設定を確認してください。"},steamClient,false,"");
            Check(!view.Find<Button>("SteamCompatibilityButton").IsEnabled,"Inherited setting cannot be removed");
            view.UpdateSteamState(new CompatibilityStatus{Available=false,Message="設定を確認できません"},steamClient,true,"");
            Check(!view.Find<Button>("SteamCompatibilityButton").IsEnabled&&!view.Find<Button>("RestartSteamButton").IsEnabled,"Unavailable/busy Steam state");
            view.SetSettings(settings,StartupMode.Administrator,"");
            var pad=new PadPreview();
            var padCard=new Border{Background=SettingsView.Brush("#191C25"),Child=pad};
            pad.SetReport(new GamepadReport(),true,true);
            RenderElement(padCard,450,330,2,Path.Combine(destination,"pad-detail.png"));
            RenderElement(padCard,450,330,1,Path.Combine(destination,"pad-preview.png"));
            pad.SetReport(new GamepadReport{Buttons=0x1169,LeftTrigger=255,LeftX=-18000,LeftY=20000,RightX=22000,RightY=-18000},true,true);
            RenderElement(padCard,450,330,2,Path.Combine(destination,"pad-pressed.png"));
            // Exercise the same replacement used by Save/Reload without touching
            // devices, settings files, Windows startup, or the running tray app.
            using(var form=new SettingsForm(null)){
                form.SetSettings(settings,StartupMode.Administrator,"");form.ShowSteamPage();
                var draft=form.GetSettings();draft.DeadzonePercent=17;draft.GlBinding.KeyCode=0x74;
                string before=L.Code;L.Select(before=="ja-JP"?"en-US":"ja-JP");
                form.RebuildLanguage(draft,StartupMode.Normal,"");
                var after=form.GetSettings();
                Check(after.DeadzonePercent==17&&after.GlBinding.KeyCode==0x74&&after.Language==draft.Language,"View replacement preserves unsaved settings");
                Check(form.SelectedStartupMode==StartupMode.Normal,"View replacement preserves pending startup mode");
                var host=(System.Windows.Forms.Integration.ElementHost)form.Controls[0];var rebuilt=(UserControl)host.Child;
                Check(((StackPanel)rebuilt.FindName("SteamPage")).Visibility==Visibility.Visible,"View replacement preserves selected page");
                Check(((Button)rebuilt.FindName("SaveButton")).Content.ToString()==L.T("action.save"),"Replacement uses selected language");
                L.Select(before);
            }
            Console.WriteLine("PASS "+L.Code+" WPF settings/chords, language replacement/reload draft preservation, Steam actions/navigation and 100/150% rendering");
        }
        private static void Render(SettingsView view,double width,double height,double scale,string path)
        {
            view.Root.Width=width;view.Root.Height=height;view.Root.Measure(new Size(width,height));view.Root.Arrange(new Rect(0,0,width,height));view.Root.UpdateLayout();
            RenderElement(view.Root,width,height,scale,path);
        }
        private static void RenderElement(FrameworkElement element,double width,double height,double scale,string path)
        {
            element.Width=width;element.Height=height;element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);bitmap.Render(element);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(path))encoder.Save(stream);
        }
    }
    internal static partial class Tests
    {
        private static void PreviewTests()
        {
            Test("Switch preview face indicators match physical buttons in both mapping modes",delegate{
                var labels=new[]{'Y','X','B','A'};var bits=new byte[]{1,2,4,8};
                foreach(bool matchLabels in new[]{false,true})for(int i=0;i<bits.Length;i++){
                    var packet=Packet();packet[5]=bits[i];var report=Decode(packet,matchLabels,8);
                    foreach(char label in labels)Check(((report.Buttons&PadPreview.FaceMask(label,matchLabels))!=0)==(label==labels[i]),"Physical "+labels[i]+", labels="+matchLabels);
                }
            });
            Test("Controller preview controls fit within the body outline",delegate{
                double[,] controls={{119,106,39},{282,164,40},{339,77,18},{373,107,18},{339,137,18},{305,107,18}};
                for(int i=0;i<controls.GetLength(0);i++)foreach(var point in new[]{new Point(controls[i,0]-controls[i,2],controls[i,1]),new Point(controls[i,0]+controls[i,2],controls[i,1]),new Point(controls[i,0],controls[i,1]-controls[i,2]),new Point(controls[i,0],controls[i,1]+controls[i,2])})
                    Check(PadPreview.Body.FillContains(point),"Control outside body: "+i+" "+point);
                foreach(double x in new[]{181.0,281.0})foreach(var point in new[]{new Point(x-10,64),new Point(x+10,64),new Point(x-10,84),new Point(x+10,84)})
                    Check(PadPreview.Body.FillContains(point),"Plus/minus outside body");
            });
        }
    }
}
