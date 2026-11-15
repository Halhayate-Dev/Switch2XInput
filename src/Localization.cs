using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace Switch2XInput
{
    [DataContract]
    internal sealed class LanguageDocument
    {
        [DataMember(Name="schemaVersion")] public int SchemaVersion {get;set;}
        [DataMember(Name="languageCode")] public string Code {get;set;}
        [DataMember(Name="displayName")] public string Name {get;set;}
        [DataMember(Name="strings")] public Dictionary<string,string> Strings {get;set;}
    }
    internal sealed class LanguageChoice
    {
        internal readonly string Code,Name;
        internal LanguageChoice(string code,string name){Code=code;Name=name;}
        public override string ToString(){return Name;}
    }
    internal sealed class LanguageCatalog
    {
        private readonly Dictionary<string,LanguageDocument> documents=new Dictionary<string,LanguageDocument>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings=new List<string>();
        private readonly LanguageDocument fallback;
        internal LanguageCatalog(LanguageDocument builtIn,string directory)
        {
            fallback=builtIn;documents["en-US"]=builtIn;
            try
            {
                if(!Directory.Exists(directory)){Warnings.Add("Language directory not found: "+directory);return;}
                foreach(string path in Directory.GetFiles(directory,"*.json").OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))
                {
                    if(Path.GetFileName(path).StartsWith("_",StringComparison.Ordinal))continue;
                    try
                    {
                        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("Language file exceeds 1 MiB.");
                        LanguageDocument doc;
                        using(var stream=File.OpenRead(path))doc=ReadDocument(stream);
                        if(doc.SchemaVersion!=1||string.IsNullOrWhiteSpace(doc.Code)||!Regex.IsMatch(doc.Code,@"^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$")||
                            !string.Equals(Path.GetFileNameWithoutExtension(path),doc.Code,StringComparison.OrdinalIgnoreCase)||
                            string.IsNullOrWhiteSpace(doc.Name)||doc.Name.Length>100||doc.Name.Any(char.IsControl)||doc.Strings==null)
                            throw new InvalidDataException("Invalid language metadata or filename.");
                        var valid=new Dictionary<string,string>(StringComparer.Ordinal);
                        foreach(var entry in doc.Strings)
                        {
                            string original;
                            if(!fallback.Strings.TryGetValue(entry.Key,out original)){Warnings.Add(Path.GetFileName(path)+": unknown key "+entry.Key);continue;}
                            if(!ValidTranslation(original,entry.Value)){Warnings.Add(Path.GetFileName(path)+": invalid text/placeholder "+entry.Key);continue;}
                            valid[entry.Key]=entry.Value;
                        }
                        foreach(string key in fallback.Strings.Keys)if(!valid.ContainsKey(key))Warnings.Add(Path.GetFileName(path)+": fallback for "+key);
                        doc.Strings=valid;documents[doc.Code]=doc;
                    }
                    catch(Exception error){Warnings.Add(Path.GetFileName(path)+": "+error.Message);}
                }
            }
            catch(Exception error){Warnings.Add(error.Message);}
        }
        internal static LanguageDocument ReadDocument(Stream stream)
        {
            return (LanguageDocument)new DataContractJsonSerializer(typeof(LanguageDocument),new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true}).ReadObject(stream);
        }
        private static HashSet<int> Arguments(string text)
        {
            var result=new HashSet<int>();
            for(int i=0;i<text.Length;i++)
            {
                if(text[i]!='{')continue;
                if(i+1<text.Length&&text[i+1]=='{'){i++;continue;}
                int start=++i;while(i<text.Length&&char.IsDigit(text[i]))i++;
                int index;if(start==i||!int.TryParse(text.Substring(start,i-start),out index)||index>31)throw new FormatException();
                result.Add(index);
            }
            return result;
        }
        internal static bool ValidTranslation(string original,string translated)
        {
            if(string.IsNullOrWhiteSpace(translated)||translated.Length>16384||translated.IndexOf('\0')>=0)return false;
            try
            {
                var expected=Arguments(original);var actual=Arguments(translated);
                if(!expected.SetEquals(actual))return false;
                var args=new object[expected.Count==0?0:expected.Max()+1];for(int i=0;i<args.Length;i++)args[i]="value";
                string.Format(CultureInfo.InvariantCulture,translated,args);return true;
            }
            catch(FormatException){return false;}
        }
        internal LanguageChoice[] Choices
        {get{return documents.Values.OrderBy(d=>d.Code=="ja-JP"?0:d.Code=="en-US"?1:2).ThenBy(d=>d.Code,StringComparer.OrdinalIgnoreCase).Select(d=>new LanguageChoice(d.Code,d.Name)).ToArray();}}
        internal string Resolve(string code){return code!=null&&documents.ContainsKey(code)?documents[code].Code:"en-US";}
        internal string DetectWindowsLanguage(CultureInfo uiCulture)
        {
            if(uiCulture==null)return "en-US";
            // Prefer an exact display-language or parent-language pack. If only
            // another regional variant is available, use it deterministically.
            for(var culture=uiCulture;culture.Name.Length>0;culture=culture.Parent)
                if(documents.ContainsKey(culture.Name))return documents[culture.Name].Code;
            foreach(var culture in Parents(uiCulture))
                foreach(var choice in Choices)
                    if(choice.Code.StartsWith(culture.Name+"-",StringComparison.OrdinalIgnoreCase))return choice.Code;
            return "en-US";
        }
        private static IEnumerable<CultureInfo> Parents(CultureInfo culture)
        {
            for(;culture.Name.Length>0;culture=culture.Parent)yield return culture;
        }
        internal string Text(string code,string key)
        {
            string value;var doc=documents[Resolve(code)];
            if(doc.Strings.TryGetValue(key,out value))return value;
            return fallback.Strings.TryGetValue(key,out value)?value:"["+key+"]";
        }
        internal IEnumerable<string> Keys {get{return fallback.Strings.Keys;}}
    }
    internal static class L
    {
        internal const string Version="0.5.2";
        private sealed class Selection
        {
            internal readonly LanguageCatalog Catalog;internal readonly string Code;internal readonly CultureInfo Culture;
            internal Selection(LanguageCatalog catalog,string code)
            {
                Catalog=catalog;Code=catalog.Resolve(code);
                try{Culture=CultureInfo.GetCultureInfo(Code);}catch(CultureNotFoundException){Culture=CultureInfo.InvariantCulture;}
            }
        }
        private static readonly object Sync=new object();
        private static volatile Selection current=Create(null,"en-US");
        private static LanguageDocument BuiltIn()
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Switch2XInput.Locale.en-US.json"))
            {
                if(stream==null)throw new InvalidOperationException("Built-in English language resource is missing.");
                return LanguageCatalog.ReadDocument(stream);
            }
        }
        private static Selection Create(string directory,string code)
        {
            var doc=BuiltIn();return new Selection(new LanguageCatalog(doc,directory??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"locales")),code);
        }
        internal static string DirectoryPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"locales");}}
        internal static string Code {get{return current.Code;}}
        internal static LanguageChoice[] Choices {get{return current.Catalog.Choices;}}
        internal static string[] Warnings {get{return current.Catalog.Warnings.ToArray();}}
        internal static string DetectWindowsLanguage(CultureInfo uiCulture){return current.Catalog.DetectWindowsLanguage(uiCulture);}
        internal static void Initialize(string code,string directory=null){lock(Sync)current=Create(directory,code);}
        internal static void Select(string code){lock(Sync)current=new Selection(current.Catalog,code);}
        internal static string T(string key,params object[] args)
        {
            var selected=current;string text=selected.Catalog.Text(selected.Code,key);
            if(args.Length==0)return text;
            try{return string.Format(selected.Culture,text,args);}
            catch(FormatException){return "["+key+"]";}
        }
        internal static void ApplyResources(ResourceDictionary resources)
        {
            foreach(string key in current.Catalog.Keys)resources["i18n."+key]=T(key);
            resources["i18n.app.version"]=T("app.version",Version);
        }
        internal static void LogWarnings(){foreach(string warning in Warnings)AppLog.Write("Localization: "+warning);}
    }
}
