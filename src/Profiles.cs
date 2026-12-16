using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;

namespace Switch2XInput
{
    [DataContract]
    public sealed class ButtonSwap
    {
        [DataMember] public string First { get; set; }
        [DataMember] public string Second { get; set; }

        // The preview and these names always describe physical Switch buttons.
        internal static readonly string[] Names =
            { "A","B","X","Y","L","R","ZL","ZR","−","+","LS","RS","↑","↓","←","→","Home" };
        private static readonly int[] Masks =
            { 0x1000,0x2000,0x4000,0x8000,0x100,0x200,1<<16,1<<17,0x20,0x10,0x40,0x80,1,2,4,8,0x400 };
        private int firstMask, secondMask;
        internal void Validate(HashSet<string> used)
        {
            int a=Array.IndexOf(Names,First), b=Array.IndexOf(Names,Second);
            if(a<0 || b<0 || !used.Add(First) || !used.Add(Second))
                throw new InvalidDataException(L.T("swap.conflict"));
            firstMask=Masks[a]; secondMask=Masks[b];
        }
        internal int Apply(int bits)
        {
            bool a=(bits&firstMask)!=0, b=(bits&secondMask)!=0;
            return a==b ? bits : bits^(firstMask|secondMask);
        }
        internal ButtonSwap Copy()
        {
            return (ButtonSwap)MemberwiseClone();
        }
    }

    [DataContract]
    public class ControllerMapping
    {
        [DataMember] public bool MatchLabels { get; set; }
        [DataMember] public int DeadzonePercent { get; set; }
        [DataMember] public ButtonBinding GlBinding { get; set; }
        [DataMember] public ButtonBinding GrBinding { get; set; }
        [DataMember] public List<ButtonSwap> Swaps { get; set; }
        internal string ProfilePath
        {
            get { var profile=this as ApplicationProfile; return profile==null ? null : profile.Executable; }
        }
        public ControllerMapping() { SetDefaults(); }
        [OnDeserializing] private void Defaults(StreamingContext context) { SetDefaults(); }
        private void SetDefaults()
        {
            DeadzonePercent=8;
            GlBinding=new ButtonBinding(); GrBinding=new ButtonBinding();
            Swaps=new List<ButtonSwap>();
        }
        internal void CopyMappingTo(ControllerMapping target)
        {
            target.MatchLabels=MatchLabels; target.DeadzonePercent=DeadzonePercent;
            target.GlBinding=GlBinding.Copy(); target.GrBinding=GrBinding.Copy();
            target.Swaps=Swaps.ConvertAll(s=>s.Copy());
        }
        internal ApplicationProfile ForApplication(string path)
        {
            var profile=new ApplicationProfile{Executable=path};
            CopyMappingTo(profile);
            return profile;
        }
        internal void ValidateMapping()
        {
            if(DeadzonePercent<0 || DeadzonePercent>50)throw new InvalidDataException(L.T("error.deadzone"));
            if(GlBinding==null)GlBinding=new ButtonBinding();
            if(GrBinding==null)GrBinding=new ButtonBinding();
            GlBinding.Validate(); GrBinding.Validate();
            if(Swaps==null)Swaps=new List<ButtonSwap>();
            var used=new HashSet<string>();
            foreach(var swap in Swaps)
            {
                if(swap==null)throw new InvalidDataException(L.T("swap.conflict"));
                swap.Validate(used);
            }
        }
    }

    [DataContract]
    public sealed class ApplicationProfile : ControllerMapping
    {
        [DataMember] public string Executable { get; set; }
        internal static string Normalize(string path)
        {
            if(string.IsNullOrWhiteSpace(path) || !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)
                || !(path.StartsWith(@"\\",StringComparison.Ordinal) || (path.Length>3 && path[1]==':' && (path[2]=='\\'||path[2]=='/'))))
                throw new InvalidDataException(L.T("profile.badPath"));
            return Path.GetFullPath(path);
        }
    }

    // Cache only the current window's identity. No process list is collected by
    // the input loop, and no foreground titles or paths are written to the log.
    internal sealed class ForegroundApp
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder path,ref int size);

        internal static string ReadPath(uint pid)
        {
            if(pid==0)return null;
            IntPtr process=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if(process==IntPtr.Zero)return null;
            try
            {
                int capacity=32768;
                var buffer=new StringBuilder(capacity);
                return QueryFullProcessImageName(process,0,buffer,ref capacity) ? buffer.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        private sealed class TestWindow
        {
            internal IntPtr Handle;
            internal string Executable;
        }
        private static volatile TestWindow test;
        internal static void SetTestWindow(IntPtr handle,string executable)
        {
            test=handle==IntPtr.Zero ? null : new TestWindow{Handle=handle,Executable=executable};
        }
        private uint lastPid;
        private IntPtr lastWindow;
        private string cachedPath;
        private long refreshAt;
        internal string Current(long now)
        {
            var window=GetForegroundWindow();
            if(window==IntPtr.Zero)return null;
            var testing=test;
            if(testing!=null && window==testing.Handle)return testing.Executable;
            uint pid;
            if(GetWindowThreadProcessId(window,out pid)==0 || pid==0)return null;
            if(pid!=lastPid || window!=lastWindow || now>=refreshAt)
            {
                lastPid=pid; lastWindow=window;
                cachedPath=ReadPath(pid);
                refreshAt=now+(cachedPath==null?500:5000);
            }
            return cachedPath;
        }
    }

    internal sealed class ProfileRouter
    {
        private readonly AppSettings defaults;
        private readonly Dictionary<string,ApplicationProfile> profiles;
        private readonly KeyboardState keyboard;
        private BackButtonMapper back;
        private int held, blocked;
        private byte? heldBack;
        internal ControllerMapping Active { get; private set; }

        internal ProfileRouter(AppSettings settings,KeyboardState state)
        {
            settings.Validate();
            defaults=settings;
            profiles=settings.Profiles.ToDictionary(p=>p.Executable,StringComparer.OrdinalIgnoreCase);
            keyboard=state;
        }
        internal void Select(string executable)
        {
            ApplicationProfile match;
            ControllerMapping next=executable!=null && profiles.TryGetValue(executable,out match)
                ? (ControllerMapping)match : defaults;
            if(ReferenceEquals(Active,next))return;
            if(back!=null)back.ReleaseAll();
            blocked=held;
            Active=next;
            back=new BackButtonMapper(next,keyboard,heldBack);
        }
        // Only buttons pressed before a profile transition are suppressed until
        // release. Sticks remain live, and the virtual controller stays attached.
        internal GamepadReport Map(byte[] packet,GamepadReport physical)
        {
            var output=physical;
            heldBack=BackButtonMapper.PhysicalButtons(packet);
            held=physical.Buttons | (physical.LeftTrigger!=0 ? 1<<16 : 0) | (physical.RightTrigger!=0 ? 1<<17 : 0);
            blocked&=held;
            int bits=held&~blocked;
            foreach(var swap in Active.Swaps)bits=swap.Apply(bits);
            output.Buttons=Protocol.FaceLayout((ushort)bits,Active.MatchLabels);
            output.LeftTrigger=(byte)((bits&(1<<16))!=0?255:0);
            output.RightTrigger=(byte)((bits&(1<<17))!=0?255:0);
            back.Apply(packet,ref output);
            return output;
        }
        internal void ReleaseAll() { keyboard.ReleaseAll(); }
    }
}
