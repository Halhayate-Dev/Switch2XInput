using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace Switch2XInput
{
    internal sealed partial class SettingsView
    {
        // Edit a private draft. Foreground changes affect only conversion, never
        // the selected editor or its unsaved fields.
        private AppSettings draft;
        private ControllerMapping editing;
        private bool selecting;
        internal string EditingPath { get { return editing==null ? null : editing.ProfilePath; } }
        private ComboBox ProfileList { get { return Find<ComboBox>("ProfileList"); } }
        private ComboBox FirstButton { get { return Find<ComboBox>("FirstButton"); } }
        private ComboBox SecondButton { get { return Find<ComboBox>("SecondButton"); } }

        private void WireProfiles()
        {
            AutomationProperties.SetName(ProfileList,L.T("profile.edit"));
            ProfileList.SelectionChanged+=delegate {
                if(selecting || ProfileList.SelectedIndex<0)return;
                StoreMapping();
                LoadMapping(ProfileList.SelectedIndex);
            };
            Button("AddProfile").Click+=delegate { BrowseApplication(); };
            Button("RunningApps").Click+=delegate { ChooseRunningApplication(); };
            Button("RemoveProfile").Click+=delegate {
                if(EditingPath==null)return;
                if(Forms.MessageBox.Show(form,L.T("profile.confirm",Path.GetFileName(EditingPath)),
                    L.T("profile.remove"),Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,
                    Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes)RemoveCurrentProfile();
            };
            AutomationProperties.SetName(FirstButton,L.T("swap.first"));
            AutomationProperties.SetName(SecondButton,L.T("swap.second"));
            FirstButton.SelectionChanged+=delegate { UpdateSwapAction(); };
            SecondButton.SelectionChanged+=delegate { UpdateSwapAction(); };
            Button("AddSwap").Click+=delegate {
                if(FirstButton.SelectedIndex<0 || SecondButton.SelectedIndex<0 ||
                    Equals(FirstButton.SelectedItem,SecondButton.SelectedItem))return;
                editing.Swaps.Add(new ButtonSwap{First=(string)FirstButton.SelectedItem,Second=(string)SecondButton.SelectedItem});
                ShowSwaps();
                Activity(L.T("notice.savePrompt"));
            };
        }

        private void BrowseApplication()
        {
            using(var picker=new Forms.OpenFileDialog{Title=L.T("profile.browse"),Filter=L.T("profile.files")+"|*.exe",
                CheckFileExists=true,Multiselect=false,RestoreDirectory=true})
                if(picker.ShowDialog(form)==Forms.DialogResult.OK)TryAddProfile(picker.FileName);
        }
        private void TryAddProfile(string path)
        {
            try { AddProfile(path); }
            catch(Exception error) { Activity(error.Message); }
        }
        private void ChooseRunningApplication()
        {
            var button=Button("RunningApps");
            var menu=new ContextMenu { PlacementTarget=button,
                Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,
                MaxHeight=360,MaxWidth=560,Background=Brush("#252936"),Foreground=Brush("#E8E8F2") };
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach(var process in Process.GetProcesses())using(process)
                {
                    try
                    {
                        if(process.MainWindowHandle==IntPtr.Zero)continue;
                        string path=ForegroundApp.ReadPath((uint)process.Id);
                        if(path!=null && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(path,Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))paths.Add(path);
                    }
                    catch(InvalidOperationException) { }
                    catch(System.ComponentModel.Win32Exception) { }
                }
            }
            catch(Exception) { Activity(L.T("profile.noWindows"));return; }
            var names=DisplayNames(paths);
            foreach(var item in paths.OrderBy(p=>names[p],StringComparer.OrdinalIgnoreCase))
            {
                string path=item;
                var entry=new MenuItem{Header=new TextBlock{Text=names[path],MaxWidth=444,TextTrimming=TextTrimming.CharacterEllipsis},
                    ToolTip=path,Style=(Style)Root.FindResource("AppChoice")};
                entry.Click+=delegate { TryAddProfile(path); };
                menu.Items.Add(entry);
            }
            if(paths.Count==0){Activity(L.T("profile.noWindows"));return;}
            menu.IsOpen=true;
        }

        private static Dictionary<string,string> DisplayNames(IEnumerable<string> paths)
        {
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var group in paths.GroupBy(path=>Path.GetFileName(path),StringComparer.OrdinalIgnoreCase))
            {
                bool duplicate=group.Count()>1;
                foreach(string path in group)
                    result[path]=Path.GetFileName(path)+(duplicate?"  ·  "+Path.GetDirectoryName(path):"");
            }
            return result;
        }

        private void StoreMapping()
        {
            if(editing==null)return;
            editing.MatchLabels=Find<ComboBox>("Layout").SelectedIndex==1;
            editing.DeadzonePercent=(int)Find<Slider>("Deadzone").Value;
            editing.GlBinding=Gl.GetBinding();editing.GrBinding=Gr.GetBinding();
        }
        private void LoadMapping(int index)
        {
            editing=index==0 ? (ControllerMapping)draft : draft.Profiles[index-1];
            Find<ComboBox>("Layout").SelectedIndex=editing.MatchLabels?1:0;
            Find<Slider>("Deadzone").Value=editing.DeadzonePercent;
            Text("DeadzoneValue").Text=editing.DeadzonePercent+"%";
            Gl.SetBinding(editing.GlBinding);Gr.SetBinding(editing.GrBinding);
            Button("RemoveProfile").IsEnabled=index!=0;
            Text("ProfileHint").Text=index==0 ? L.T("profile.defaultHint") : editing.ProfilePath;
            Text("ProfileHint").ToolTip=editing.ProfilePath;
            ProfileList.ToolTip=editing.ProfilePath;
            ShowSwaps();
        }
        private void RefreshChoices(string selected)
        {
            selecting=true;
            try
            {
                ProfileList.Items.Clear();
                ProfileList.Items.Add(L.T("profile.default"));
                var names=DisplayNames(draft.Profiles.Select(p=>p.Executable));
                foreach(var profile in draft.Profiles)ProfileList.Items.Add(names[profile.Executable]);
                ProfileList.SelectedIndex=draft.Profiles.FindIndex(p=>string.Equals(p.Executable,selected,StringComparison.OrdinalIgnoreCase))+1;
                LoadMapping(ProfileList.SelectedIndex);
            }
            finally { selecting=false; }
        }
        internal void SelectProfile(string path)
        {
            ProfileList.SelectedIndex=draft.Profiles.FindIndex(p=>string.Equals(p.Executable,path,StringComparison.OrdinalIgnoreCase))+1;
        }
        internal void AddProfile(string path)
        {
            path=ApplicationProfile.Normalize(path);
            StoreMapping();
            bool exists=draft.Profiles.Any(p=>string.Equals(p.Executable,path,StringComparison.OrdinalIgnoreCase));
            if(!exists)draft.Profiles.Add(draft.ForApplication(path));
            RefreshChoices(path);
            Activity(L.T(exists?"profile.existing":"profile.added",Path.GetFileName(path)));
        }
        internal void RemoveCurrentProfile()
        {
            if(EditingPath==null)return;
            draft.Profiles.Remove((ApplicationProfile)editing);
            RefreshChoices(null);
            Activity(L.T("profile.removed"));
        }
        private void UpdateSwapAction()
        {
            Button("AddSwap").IsEnabled=FirstButton.SelectedIndex>=0 && SecondButton.SelectedIndex>=0 &&
                !Equals(FirstButton.SelectedItem,SecondButton.SelectedItem);
        }
        private void ShowSwaps()
        {
            var list=Find<WrapPanel>("SwapList");
            list.Children.Clear();
            var remaining=new List<string>(ButtonSwap.Names);
            foreach(var pair in editing.Swaps)
            {
                remaining.Remove(pair.First);remaining.Remove(pair.Second);
                string label=pair.First+"   ↔   "+pair.Second;
                var remove=new Button{Content=label+"     ×",Margin=new Thickness(0,10,8,0),Padding=new Thickness(12,6,12,6),
                    Background=Brush("#39324C"),Foreground=Brush("#E3D7FF"),ToolTip=L.T("swap.remove",label)};
                AutomationProperties.SetName(remove,L.T("swap.remove",label));
                ButtonSwap captured=pair;
                remove.Click+=delegate { editing.Swaps.Remove(captured);ShowSwaps();Activity(L.T("notice.savePrompt")); };
                list.Children.Add(remove);
            }
            FirstButton.ItemsSource=remaining.ToArray(); SecondButton.ItemsSource=remaining.ToArray();
            FirstButton.SelectedIndex=remaining.Count>=2?0:-1;
            SecondButton.SelectedIndex=remaining.Count>=2?1:-1;
            Find<Grid>("SwapSelectors").Visibility=remaining.Count>=2?Visibility.Visible:Visibility.Collapsed;
            UpdateSwapAction();
        }
    }
}
