using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows;

namespace Switch2XInput
{
    internal static partial class Tests
    {
        private static LanguageDocument English()
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Switch2XInput.Locale.en-US.json"))return LanguageCatalog.ReadDocument(stream);
        }
        private static void WithLanguages(Action<string> body)
        {
            string directory=Path.Combine(Path.GetTempPath(),"Switch2XInput-language-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            try{body(directory);}
            finally{foreach(string file in Directory.GetFiles(directory))File.Delete(file);Directory.Delete(directory);}
        }
        private static void WriteLanguage(string directory,string filename,LanguageDocument document)
        {
            using(var stream=File.Create(Path.Combine(directory,filename)))new DataContractJsonSerializer(typeof(LanguageDocument),new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true}).WriteObject(stream,document);
        }
        private static LanguageDocument French(Dictionary<string,string> strings)
        {return new LanguageDocument{SchemaVersion=1,Code="fr-FR",Name="Français",Strings=strings};}
        private static void LocalizationTests()
        {
            Test("Shipped Japanese and English have complete compatible keys",delegate{
                var original=English();Check(original.Strings.Count>200,"Expected application coverage");
                foreach(string code in new[]{"ja-JP","en-US"}){
                    LanguageDocument document;using(var stream=File.OpenRead(Path.Combine(L.DirectoryPath,code+".json")))document=LanguageCatalog.ReadDocument(stream);
                    Check(original.Strings.Keys.OrderBy(k=>k).SequenceEqual(document.Strings.Keys.OrderBy(k=>k)),"Key parity "+code);
                    foreach(var entry in document.Strings)Check(LanguageCatalog.ValidTranslation(original.Strings[entry.Key],entry.Value),"Invalid translation "+code+":"+entry.Key);
                }
                L.Initialize("ja-JP");Check(!L.Warnings.Any(w=>w.StartsWith("ja-JP.json:")||w.StartsWith("en-US.json:")),"Shipped packs must load without warnings");
            });
            Test("Missing language directory and unknown language use embedded English",delegate{WithLanguages(delegate(string directory){
                var catalog=new LanguageCatalog(English(),Path.Combine(directory,"missing"));
                Check(catalog.Resolve("ja-JP")=="en-US"&&catalog.Text("ja-JP","action.save")=="Save settings","Embedded fallback");
                Check(catalog.Warnings.Count==1,"Missing directory diagnostic");
            });});
            Test("Custom language discovered without rebuilding and accepts reordered placeholders",delegate{WithLanguages(delegate(string directory){
                WriteLanguage(directory,"fr-FR.json",French(new Dictionary<string,string>{{"action.save","Enregistrer"},{"calibration.sides","Droite : {1} / Gauche : {0}"}}));
                var catalog=new LanguageCatalog(English(),directory);Check(catalog.Resolve("FR-fr")=="fr-FR","Case-insensitive code");
                Check(catalog.Choices.Any(c=>c.Code=="fr-FR"&&c.Name=="Français"),"Custom language metadata");
                Check(catalog.Text("fr-FR","action.save")=="Enregistrer","Custom text");
                Check(catalog.Text("fr-FR","action.exit")==English().Strings["action.exit"],"Partial pack English fallback");
                L.Initialize("fr-FR",directory);Check(L.T("calibration.sides","L","R")=="Droite : R / Gauche : L","Reordered formatting");
            });});
            Test("Malformed JSON and invalid metadata cannot break remaining languages",delegate{WithLanguages(delegate(string directory){
                File.WriteAllText(Path.Combine(directory,"de-DE.json"),"{oops",new UTF8Encoding(false));
                var doc=French(new Dictionary<string,string>{{"action.save","Enregistrer"}});doc.SchemaVersion=99;WriteLanguage(directory,"fr-FR.json",doc);
                doc.SchemaVersion=1;WriteLanguage(directory,"es-ES.json",doc);
                var catalog=new LanguageCatalog(English(),directory);Check(catalog.Choices.Length==1&&catalog.Resolve("fr-FR")=="en-US","Invalid packs ignored");
                Check(catalog.Warnings.Count==3,"Invalid packs diagnosed");
            });});
            Test("Malformed placeholders blank values and unknown keys fall back per string",delegate{WithLanguages(delegate(string directory){
                WriteLanguage(directory,"fr-FR.json",French(new Dictionary<string,string>{{"app.version","Version {5}"},{"action.save"," "},{"notice.saved","OK {"},{"extra.key","Ignore"},{"action.exit","Quitter"}}));
                var catalog=new LanguageCatalog(English(),directory);
                foreach(string key in new[]{"app.version","action.save","notice.saved"})Check(catalog.Text("fr-FR",key)==English().Strings[key],"Fallback "+key);
                Check(catalog.Text("fr-FR","action.exit")=="Quitter"&&catalog.Text("fr-FR","extra.key")=="[extra.key]","Valid sibling retained / unknown ignored");
            });});
            Test("Format validation preserves argument sets and escaped braces",delegate{
                Check(LanguageCatalog.ValidTranslation("{0} {1}","{1} / {0}"),"Reordering");
                Check(LanguageCatalog.ValidTranslation("{0}","{{value}} {0}"),"Escaped braces");
                Check(!LanguageCatalog.ValidTranslation("{0}","text")&&!LanguageCatalog.ValidTranslation("plain","{0}")&&!LanguageCatalog.ValidTranslation("plain","oops }"),"Invalid format");
                Check(!LanguageCatalog.ValidTranslation("plain",null)&&!LanguageCatalog.ValidTranslation("plain","x\0"),"Null/NUL");
            });
            Test("Language reload rereads edits and treats XAML-like values as text",delegate{WithLanguages(delegate(string directory){
                var doc=French(new Dictionary<string,string>{{"action.save","<Button/> & text"}});WriteLanguage(directory,"fr-FR.json",doc);L.Initialize("fr-FR",directory);
                var resources=new ResourceDictionary();L.ApplyResources(resources);Check((string)resources["i18n.action.save"]=="<Button/> & text","Translation must remain inert string");
                doc.Strings["action.save"]="Nouveau";WriteLanguage(directory,"fr-FR.json",doc);L.Initialize("fr-FR",directory);Check(L.T("action.save")=="Nouveau","Updated file loaded");
                File.Delete(Path.Combine(directory,"fr-FR.json"));L.Initialize("fr-FR",directory);Check(L.Code=="en-US","Removed pack fallback");
            });});
            L.Initialize("ja-JP");
            Test("Legacy settings detect Windows UI language and selection survives serialization and copy",delegate{
                var serializer=new DataContractJsonSerializer(typeof(AppSettings));AppSettings settings;
                using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"MatchLabels\":true,\"DeadzonePercent\":8}")))settings=(AppSettings)serializer.ReadObject(stream);
                settings.Validate();Check(settings.Language==L.DetectWindowsLanguage(CultureInfo.CurrentUICulture)&&settings.MatchLabels,"Legacy migration");
                settings.Language="en-US";var copy=settings.Copy();Check(copy.Language=="en-US","Copy");
                using(var stream=new MemoryStream()){serializer.WriteObject(stream,copy);stream.Position=0;Check(((AppSettings)serializer.ReadObject(stream)).Language=="en-US","Serialization");}
                settings.Language=null;settings.Validate();Check(settings.Language==L.DetectWindowsLanguage(CultureInfo.CurrentUICulture),"Null setting default");
            });
            FirstLaunchLanguageTests();
            L.Initialize("ja-JP");
        }
        private static void FirstLaunchLanguageTests()
        {
            Test("Windows display-language detection handles Japanese English variants and unsupported languages",delegate{WithLanguages(delegate(string directory){
                File.Copy(Path.Combine(L.DirectoryPath,"ja-JP.json"),Path.Combine(directory,"ja-JP.json"));
                var catalog=new LanguageCatalog(English(),directory);
                foreach(string code in new[]{"ja-JP","ja"})Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo(code))=="ja-JP","Japanese "+code);
                foreach(string code in new[]{"en-US","en-GB","en-AU","de-DE","ko-KR"})Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo(code))=="en-US","English/fallback "+code);
                Check(catalog.DetectWindowsLanguage(CultureInfo.InvariantCulture)=="en-US"&&catalog.DetectWindowsLanguage(null)=="en-US","No UI language");
            });});
            Test("Auto-detection discovers custom exact parent and regional language packs",delegate{WithLanguages(delegate(string directory){
                WriteLanguage(directory,"fr-FR.json",French(new Dictionary<string,string>{{"action.save","Enregistrer"}}));
                var catalog=new LanguageCatalog(English(),directory);
                Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo("fr-FR"))=="fr-FR","Exact custom pack");
                Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo("fr-CA"))=="fr-FR","Regional fallback");
                var neutral=French(new Dictionary<string,string>{{"action.save","Enregistrer"}});neutral.Code="fr";WriteLanguage(directory,"fr.json",neutral);
                catalog=new LanguageCatalog(English(),directory);
                Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo("fr-CA"))=="fr","Parent pack preferred to a different region");
                Check(catalog.DetectWindowsLanguage(CultureInfo.GetCultureInfo("fr-FR"))=="fr-FR","Exact pack preferred to parent");
            });});
            Test("First launch detects and persists language once across later Windows UI changes",delegate{WithLanguages(delegate(string directory){
                string path=Path.Combine(directory,"settings.json");bool detected;
                var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("ja-JP"),out detected);
                Check(detected&&settings.Language=="ja-JP"&&!File.Exists(path),"Detection does not write before instance ownership");
                Check(SettingsStore.SaveDetectedLanguage(settings,detected,path),"First owner remembers selected language");
                byte[] saved=File.ReadAllBytes(path);
                settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("en-US"),out detected);
                Check(!detected&&settings.Language=="ja-JP","Saved choice wins over later OS changes");
                Check(!SettingsStore.SaveDetectedLanguage(settings,detected,path)&&saved.SequenceEqual(File.ReadAllBytes(path)),"Later launches do not rewrite settings");
            });});
            Test("Legacy settings without language preserve mappings and startup preferences when detected",delegate{WithLanguages(delegate(string directory){
                string path=Path.Combine(directory,"settings.json");
                File.WriteAllText(path,"{\"MatchLabels\":true,\"DeadzonePercent\":12,\"StartConversionOnLaunch\":false,\"StartupInTray\":false,\"GlBinding\":{\"Kind\":2,\"KeyCode\":112,\"Modifiers\":1},\"GrBinding\":{\"Kind\":2,\"KeyCode\":115,\"Modifiers\":1}}",new UTF8Encoding(false));
                bool detected;var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("en-GB"),out detected);
                Check(detected&&settings.Language=="en-US","Missing language detected");
                Check(settings.MatchLabels&&settings.DeadzonePercent==12&&!settings.StartConversionOnLaunch&&!settings.StartupInTray,"Legacy options");
                Check(settings.GlBinding.KeyCode==112&&settings.GrBinding.KeyCode==115&&settings.GlBinding.Modifiers==1&&settings.GrBinding.Modifiers==1,"Legacy chords");
                SettingsStore.SaveDetectedLanguage(settings,detected,path);
                settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("ja-JP"),out detected);
                Check(!detected&&settings.Language=="en-US"&&settings.GrBinding.KeyCode==115&&!settings.StartupInTray,"Migrated settings round trip");
            });});
            Test("Explicit saved languages are respected even when their pack is unavailable",delegate{WithLanguages(delegate(string directory){
                string path=Path.Combine(directory,"settings.json");
                foreach(string code in new[]{"ja-JP","en-US","fr-FR"}){
                    SettingsStore.Save(new AppSettings{Language=code},path);byte[] saved=File.ReadAllBytes(path);bool detected;
                    var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("en-GB"),out detected);
                    Check(!detected&&settings.Language==code,"Explicit preference "+code);
                    Check(!SettingsStore.SaveDetectedLanguage(settings,detected,path)&&saved.SequenceEqual(File.ReadAllBytes(path)),"Explicit preference is untouched");
                }
            });});
            Test("Empty language detects but damaged or invalid settings are never replaced automatically",delegate{WithLanguages(delegate(string directory){
                string path=Path.Combine(directory,"settings.json");bool detected;
                foreach(string json in new[]{"{\"Language\":null}","{\"Language\":\"\"}","{\"Language\":\"  \"}"}){
                    File.WriteAllText(path,json,new UTF8Encoding(false));var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("en-AU"),out detected);
                    Check(detected&&settings.Language=="en-US","Blank language detection");
                }
                foreach(string json in new[]{"{broken","null","{\"DeadzonePercent\":99}"}){
                    File.WriteAllText(path,json,new UTF8Encoding(false));byte[] saved=File.ReadAllBytes(path);
                    var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("ja-JP"),out detected);
                    Check(!detected&&settings.Language=="ja-JP","Invalid settings use detected display without saving");
                    Check(!SettingsStore.SaveDetectedLanguage(settings,detected,path)&&saved.SequenceEqual(File.ReadAllBytes(path)),"Corrupt settings preserved");
                }
            });});
            Test("Language persistence failure keeps the selected language usable",delegate{WithLanguages(delegate(string directory){
                bool detected;string path=Path.Combine(directory,"missing","settings.json");
                var settings=SettingsStore.Load(path,CultureInfo.GetCultureInfo("en-US"),out detected);
                Check(detected&&!SettingsStore.SaveDetectedLanguage(settings,detected,path)&&settings.Language=="en-US","No write permission / missing parent must not prevent launch");
            });});
            Test("Default selection follows display language independently of numeric formatting",delegate{
                var ui=System.Threading.Thread.CurrentThread.CurrentUICulture;var format=System.Threading.Thread.CurrentThread.CurrentCulture;
                try{
                    System.Threading.Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("ja-JP");
                    System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("en-US");
                    var settings=new AppSettings();settings.Validate();Check(settings.Language=="ja-JP","Japanese display / English formatting");
                    System.Threading.Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("en-GB");
                    System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("ja-JP");
                    settings=new AppSettings();settings.Validate();Check(settings.Language=="en-US","English display / Japanese formatting");
                }finally{System.Threading.Thread.CurrentThread.CurrentUICulture=ui;System.Threading.Thread.CurrentThread.CurrentCulture=format;}
            });
        }
    }
}
