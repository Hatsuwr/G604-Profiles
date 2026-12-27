using System;
using System.IO;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace G604 {
internal sealed class SwitchOptions {
    public bool Enabled,HideIcon,Startup;
    public int DefaultSlot=1;
    public string Unit="";
    public Dictionary<string,int> Rules=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    public SwitchOptions Copy(){
        var copy=(SwitchOptions)MemberwiseClone();
        copy.Rules=new Dictionary<string,int>(Rules,StringComparer.OrdinalIgnoreCase);return copy;
    }
    public static string Normalize(string input){
        var key=(input??"").Trim().Trim('"').Trim().Replace('/','\\');
        var file=Path.GetFileName(key);
        if(file.Length<=4||!file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||
           file.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new InvalidDataException("Enter an executable name such as chrome.exe or browse for a program.");
        if(file==key)return key;
        if(key.Length<4 || key[1]!=':' || key[2]!='\\' || !Char.IsLetter(key[0]) ||
            key.Substring(2).IndexOfAny(new[]{':','*','?','"'})>=0)
            throw new InvalidDataException("Use a full local path or just the executable name.");
        return Path.GetFullPath(key);
    }
    public int Match(string path){
        int n;
        if(!Enabled||String.IsNullOrEmpty(path))return 0;
        return Rules.TryGetValue(path,out n)||Rules.TryGetValue(Path.GetFileName(path),out n)?n:DefaultSlot;
    }
    public bool Uses(int n){return Enabled&&(DefaultSlot==n||Rules.ContainsValue(n));}
    public void Validate(){
        if(DefaultSlot<1||DefaultSlot>5||Rules.Any(x=>x.Value<1||x.Value>5||Normalize(x.Key)!=x.Key))
            throw new InvalidDataException("Choose an onboard slot from 1 to 5 for every app.");
        if(Enabled && (String.IsNullOrWhiteSpace(Unit)||Rules.Count==0))
            throw new InvalidDataException("Connect the G604 and assign at least one app before enabling switching.");
        if(!Enabled&&!Startup)HideIcon=false;
    }
    public void Bind(ImageData x) {
        if(Enabled){
            if(x==null||x.Mode!=1||x.Firmware!="21.1.14")
                throw new InvalidDataException("First activate an onboard profile on your G604 with firmware 21.1.14.");
            for(int n=1;n<=5;n++)if(Uses(n)){
                if(!x.Enabled(n)||x.S[n][0]!=1)
                    throw new InvalidDataException("Enable and save slot "+n+" at 1,000 Hz first.");
                ImageData.Clicks(x.S[n]);
                for(int i=0;i<32;i++){
                    var b=ImageData.Button(x.S[n],i);
                    if(ImageData.Macro(b)&&x.Sequence(b)==null)
                        throw new InvalidDataException("Slot "+n+" includes an unsupported macro. Use a different slot for automatic switching.");
                }
            }
            Unit=x.Unit;
        }
        Validate();
    }
    public static SwitchOptions Load(string file){
        if(!File.Exists(file))return new SwitchOptions();
        if(new FileInfo(file).Length>1048576)throw new InvalidDataException("The app list is too large.");
        var settings=new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null};
        XElement root;
        using(var reader=System.Xml.XmlReader.Create(file,settings))root=XElement.Load(reader);
        if(root.Name!="G604"||(string)root.Attribute("format")!="1")throw new InvalidDataException("Unrecognized app list.");
        var x=new SwitchOptions{Enabled=(bool)root.Attribute("enabled"),Startup=(bool)root.Attribute("startup"),
            HideIcon=(bool)root.Attribute("hideIcon"),DefaultSlot=(int)root.Attribute("defaultSlot"),Unit=(string)root.Attribute("mouse")??""};
        foreach(var r in root.Elements("App"))x.Rules.Add(Normalize((string)r.Attribute("exe")),(int)r.Attribute("slot"));
        x.Validate();return x;
    }
    public void Save(string file,Action<bool> setStartup) {
        Validate();
        var xml=new XElement("G604",new XAttribute("format","1"),new XAttribute("enabled",Enabled),new XAttribute("startup",Startup),
            new XAttribute("hideIcon",HideIcon),new XAttribute("defaultSlot",DefaultSlot),new XAttribute("mouse",Unit??""),
            Rules.OrderBy(k=>k.Key).Select(k=>new XElement("App",new XAttribute("exe",k.Key),new XAttribute("slot",k.Value))));
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        var before=temp+".old";
        bool existed=File.Exists(file);
        try {
            xml.Save(temp);
            Load(temp);
            if(existed)File.Replace(temp,file,before);else File.Move(temp,file);
            try{setStartup(Startup);}
            catch{
                if(existed)File.Replace(before,file,null);else File.Delete(file);
                throw;
            }
        }finally{
            try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}
        }
        try{if(File.Exists(before))File.Delete(before);}catch(IOException){}
    }
    internal static readonly string SettingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"G604 Profiles","Apps.xml");
    internal static string Command(string exe){return "\""+exe+"\" --background";}
    internal static void SetStartup(bool enable){
        const string sub=@"Software\Microsoft\Windows\CurrentVersion\Run",key="G604 Profiles";
        string line=Command(Assembly.GetExecutingAssembly().Location);
        using(var k=enable?Registry.CurrentUser.CreateSubKey(sub):Registry.CurrentUser.OpenSubKey(sub,true)){
            if(k==null)return;
            var old=k.GetValue(key) as string;
            if(old!=null && !old.EndsWith("G604 Profiles.exe\" --background",StringComparison.OrdinalIgnoreCase) && old!=line){
                if(enable)throw new InvalidOperationException("A different startup entry already uses this name.");
                return;
            }
            if(enable)k.SetValue(key,line,RegistryValueKind.String);
            else if(old!=null)k.DeleteValue(key,false);
        }
    }
}
}
