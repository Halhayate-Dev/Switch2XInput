using System;
using System.IO;
using System.Globalization;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Collections.Generic;

namespace Switch2XInput
{
    [DataContract]
    public sealed class AppSettings : ControllerMapping
    {
        [DataMember] public string Language { get; set; }
        [DataMember] public bool StartConversionOnLaunch { get; set; }
        [DataMember] public bool StartupInTray { get; set; }
        [DataMember] public List<ApplicationProfile> Profiles { get; set; }

        public AppSettings() { SetAppDefaults(); }
        [OnDeserializing] private void AppDefaults(StreamingContext context) { SetAppDefaults(); }
        private void SetAppDefaults()
        {
            StartConversionOnLaunch=true; StartupInTray=true;
            Profiles=new List<ApplicationProfile>();
        }
        public AppSettings Copy()
        {
            var copy=new AppSettings{Language=Language, StartConversionOnLaunch=StartConversionOnLaunch,
                StartupInTray=StartupInTray, Profiles=Profiles.ConvertAll(p=>p.ForApplication(p.Executable))};
            CopyMappingTo(copy);
            return copy;
        }
        public void Validate()
        {
            if(string.IsNullOrWhiteSpace(Language))Language=L.DetectWindowsLanguage(CultureInfo.CurrentUICulture);
            ValidateMapping();
            if(Profiles==null)Profiles=new List<ApplicationProfile>();
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var profile in Profiles)
            {
                if(profile==null)throw new InvalidDataException(L.T("profile.badPath"));
                profile.Executable=ApplicationProfile.Normalize(profile.Executable);
                if(!paths.Add(profile.Executable))throw new InvalidDataException(L.T("profile.duplicate"));
                profile.ValidateMapping();
            }
        }
    }

    internal static class SettingsStore
    {
        internal static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json"); } }
        internal static AppSettings Load()
        {
            bool detected;return Load(out detected);
        }
        internal static AppSettings Load(out bool detected)
        { return Load(FilePath,CultureInfo.CurrentUICulture,out detected); }
        internal static AppSettings Load(string path,CultureInfo uiCulture,out bool detected)
        {
            detected=false;
            try
            {
                var settings=new AppSettings();
                if(File.Exists(path))using(var stream=File.OpenRead(path))
                    settings=(AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(stream);
                bool missing=string.IsNullOrWhiteSpace(settings.Language);
                if(missing)settings.Language=L.DetectWindowsLanguage(uiCulture);
                settings.Validate();detected=missing;return settings;
            }
            catch (Exception error)
            {
                // A damaged or unreadable file must not be overwritten just to
                // remember the detected language. Explicit Save can repair it.
                AppLog.Write(L.T("log.settingsFallback")+error.Message);
                return new AppSettings{Language=L.DetectWindowsLanguage(uiCulture)};
            }
        }
        internal static void Save(AppSettings settings)
        { Save(settings,FilePath); }
        internal static void Save(AppSettings settings,string path)
        {
            settings.Validate();
            string temporary = path + ".tmp";
            using (var stream = File.Create(temporary)) new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(stream, settings);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        internal static bool SaveDetectedLanguage(AppSettings settings,bool detected,string path=null)
        {
            if(!detected)return false;
            try{Save(settings,path??FilePath);return true;}
            catch(IOException error){AppLog.Write(L.T("log.languageSaveFailed",error.Message));}
            catch(UnauthorizedAccessException error){AppLog.Write(L.T("log.languageSaveFailed",error.Message));}
            return false;
        }
    }

    internal static class AppLog
    {
        private static readonly object Sync = new object();
        internal static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Switch2XInput.log"); } }
        internal static void Write(string message)
        {
            lock (Sync) try
            {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1024 * 1024)
                {
                    string previous = FilePath + ".previous";
                    if (File.Exists(previous)) File.Delete(previous);
                    File.Move(FilePath, previous);
                }
                File.AppendAllText(FilePath, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
