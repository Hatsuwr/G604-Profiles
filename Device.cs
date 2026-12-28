using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading;
namespace G604 {
internal delegate byte[] Exchange(byte index, byte op, params byte[] parameters);
internal sealed class Device {
    readonly Exchange ask;
    readonly byte info, profile, rate;
    byte battery;
    readonly string unit;
    readonly string version;
    public Device(Exchange handler) {
        ask=handler;
        info=Lookup(3);
        var id=Identify();
        unit=BitConverter.ToString(id,1,4);
        version=Firmware(id);
        profile=Lookup(0x8100);
        var caps=ask(profile,0);
        Guard(caps.Take(10).SequenceEqual(new byte[]{1,3,1,5,1,16,16,0,255,10}),"Unexpected G604 profile memory format.");
        rate=Lookup(0x8060);
    }
    static void Guard(bool ok,string why){ ImageData.Check(ok,why); }
    string Firmware(byte[] id){
        string result=null;
        for(byte i=0;i<id[0];i++){
            var b=ask(info,16,i);
            if((b[0]&15)==0 && b[1]=='M' && b[2]=='P' && b[3]=='M')
                result=String.Format("{0:X}.{1:X}.{2:X}",b[4],b[5],ImageData.Word(b,6));
        }
        Guard(result!=null,"Unrecognized G604 firmware.");
        return result;
    }
    byte Lookup(int feature) {
        byte f=ask(0,0,(byte)(feature>>8),(byte)feature)[0];
        Guard(f>0&&f<254,"Mouse did not report the expected G604 features.");return f;
    }
    byte[] Identify(){
        var id=ask(info,0);
        Guard(id[0]>0&&id[0]<8 && id.Skip(7).Take(6).SequenceEqual(new byte[]{176,36,64,133,0,0}),
              "The receiver did not identify a G604. No settings changed.");
        Guard(unit==null || unit==BitConverter.ToString(id,1,4),"Mouse changed. Refresh and try again.");
        return id;
    }
    public byte[] Sector(int n){
        Guard(n>=0 && n<16,"Unexpected sector.");
        byte[] s=new byte[255];
        for(int i=0;i<240;i+=16)Array.Copy(ask(profile,0x50,0,(byte)n,0,(byte)i),0,s,i,16);
        var tail=ask(profile,0x50,0,(byte)n,0,239);
        Guard(s[239]==tail[0],"Inconsistent sector read. Refresh the mouse.");
        Array.Copy(tail,0,s,239,16);return s;
    }
    int Mode(){return ask(profile,0x20)[0];}
    int Selected(){return ImageData.Word(ask(profile,0x40),0);}
    public int ReadActiveSlot(){
        int mode=Mode();
        if(mode==2)return 0;
        Guard(mode==1,"Unexpected G604 control mode.");
        int slot=Selected();
        Guard(slot>=1 && slot<=5,"Unexpected active profile.");
        return slot;
    }
    // An automatic request has no trusted snapshot. Read only the directory,
    // requested profile and the sequence sectors it actually references.
    public int AutoSelect(string expectedUnit,int n,Func<bool> stillWanted){
        Guard(n>=1 && n<=5,"Choose a saved profile from slot 1 through 5.");
        Guard(stillWanted!=null,"Missing foreground application check.");
        if(!stillWanted())return 0;
        Guard(unit==expectedUnit,"A different G604 is paired.");
        Guard(version=="21.1.14","Automatic switching requires G604 firmware 21.1.14.");
        Identify();
        int current=ReadActiveSlot();
        Guard(current!=0,"Activate an onboard slot before using automatic switching.");
        // Nothing needs loading when the requested slot is already in use.
        // Verify the active slot and rate without reading profile or macro pages.
        if(current==n){
            Guard(ask(rate,0x10)[0]==1,"The active slot is not reporting 1,000 Hz.");
            Guard(ReadActiveSlot()==n,"The active profile changed during automatic switching.");
            Identify();
            return stillWanted()?n:0;
        }
        var directory=Sector(0);
        Guard(ImageData.Crc(directory,253)==ImageData.Word(directory,253) && ImageData.Word(directory,20)==65535,
              "The profile directory is damaged or unsupported.");
        for(int i=0;i<5;i++)
            Guard(ImageData.Word(directory,4*i)==i+1 && directory[4*i+2]<2,"Unexpected profile directory layout.");
        Guard(directory[4*current-2]==1 && directory[4*n-2]==1,"The current and requested profiles must be enabled.");
        if(!stillWanted())return 0;
        var target=Sector(n);
        ImageData.VerifySlot(target);
        ImageData.Clicks(target);
        Guard(target[0]==1,"Save the profile at 1,000 Hz before using it.");
        var pages=new byte[16][];
        for(int i=0;i<32;i++){
            var b=ImageData.Button(target,i);
            if(!ImageData.Macro(b))continue;
            int page=ImageData.Page(b),offset=ImageData.Word(b,2);
            Guard(b[0]==0 && page>=6 && page<16 && offset<255,"Invalid or unsupported onboard macro pointer.");
            byte[] code=MacroBank.Read(b,p=>{
                if(!stillWanted())return null;
                return pages[p]??(pages[p]=Sector(p));
            });
            if(!stillWanted())return 0;
            Guard(code!=null,"Automatic switching requires a recognized onboard key sequence.");
        }
        if(!stillWanted())return 0;
        Guard(Firmware(Identify())==version && Lookup(0x8100)==profile,"The mouse or firmware changed during automatic switching.");
        // Recheck the directory entry and both checksums after reading dependent pages.
        byte entryBlock=(byte)(n==5?16:0);
        Guard(ask(profile,0x50,0,0,0,entryBlock).SequenceEqual(directory.Skip(entryBlock).Take(16)) &&
              ask(profile,0x50,0,0,0,239).SequenceEqual(directory.Skip(239)) &&
              ask(profile,0x50,0,(byte)n,0,239).SequenceEqual(target.Skip(239)),
              "The onboard profiles changed during automatic switching.");
        int active=ReadActiveSlot();
        Guard(active==current || active==n,"The active profile changed during automatic switching.");
        if(active!=n){
            Identify();
            Guard(Mode()==1,"The mouse left onboard mode during automatic switching.");
            if(!stillWanted())return 0;
            ask(profile,0x30,0,(byte)n);
        }
        // Some receivers acknowledge before the new slot is reported. Retry
        // readback only, and yield immediately if a newer focus event arrives.
        foreach(int delay in new[]{0,15,30,60,115}){
            if(!stillWanted())return 0;
            if(delay>0)Thread.Sleep(delay);
            int slot=ReadActiveSlot();
            Guard(slot!=0,"The mouse left onboard mode during automatic switching.");
            if(slot==n && ask(rate,0x10)[0]==1 && ReadActiveSlot()==n){
                Identify();
                return stillWanted()?n:0;
            }
            if(active==n)break;
        }
        throw new InvalidDataException("The requested onboard slot could not be verified at 1,000 Hz.");
    }
    // Optional live monitor. Reopen after disconnect, using a fresh device.
    // Each sample reads sensor 0 once without touching onboard profile data.
    public Func<int> OpenDpiReader(ImageData expected){
        Identify();
        Guard(expected!=null && unit==expected.Unit && version==expected.Firmware,
              "The G604 identity changed. Refresh before monitoring DPI.");
        byte index=Lookup(0x2201);
        return delegate {
            byte[] reply=ask(index,0x20,0);
            Guard(reply!=null && reply.Length==16 && reply[0]==0,"Invalid G604 DPI sensor response.");
            int value=ImageData.Word(reply,1);
            Guard(value>=100 && value<=25600 && value%50==0,"Invalid G604 DPI value.");
            return value;
        };
    }
    public ImageData Read() {
        // Only a full read needs the battery feature. Cache its index for this
        // connection, but take a fresh charge reading on every full read.
        if(battery==0)battery=Lookup(0x1000);
        var x=new ImageData{Unit=unit,Firmware=version,S=new byte[16][],Mode=Mode()};
        x.Current=x.Mode==1? Selected():0;
        for(int i=0;i<16;i++)x.S[i]=Sector(i);
        int period=ask(rate,0x10)[0];
        x.Rate=period>0?1000/period:0;
        x.Battery=ask(battery,0)[0];
        x.Verify();
        Identify();
        Guard(x.Mode==Mode() && (x.Mode!=1 || x.Current==Selected()),"The active profile changed during the read. Refresh to try again.");
        return x;
    }
    void SameMouse(ImageData expected){
        Identify();
        Guard(unit==expected.Unit && expected.Firmware==version && Lookup(0x8100)==profile,"A different mouse was detected. Refresh.");
        Guard(version=="21.1.14","This firmware can be inspected but changes are limited to the G604 with firmware 21.1.14.");
    }
    void SameMode(ImageData expected){
        Guard(Mode()==expected.Mode && (expected.Mode==2 || Selected()==expected.Current),"The mouse switched profiles. Refresh before trying again.");
    }
    // Only explicit activation enters onboard mode. Reading, editing,
    // and backing up never switch modes or write to the live DPI sensor.
    public ImageData Switch(ImageData expected,int n) {
        Guard(n>=1 && n<=5,"Choose a saved profile from slot 1 through 5.");
        expected.Verify(); SameMouse(expected); SameMode(expected);
        Guard(Sector(0).SequenceEqual(expected.S[0]),"Slot list changed. Refresh the mouse.");
        Guard(expected.Enabled(n),"Save this slot as enabled before using it.");
        Guard(Sector(n).SequenceEqual(expected.S[n]),"This profile has changed. Refresh the mouse.");
        ImageData.Clicks(expected.S[n]);
        Guard(expected.S[n][0]==1,"Save the profile at 1,000 Hz before using it.");
        var refs=new HashSet<int>();
        foreach(var b in Enumerable.Range(0,32).Select(j=>ImageData.Button(expected.S[n],j)).Where(ImageData.Macro)){
            refs.Add(ImageData.Page(b));
            MacroBank.Read(b,p=>expected.S[p],refs);
        }
        foreach(int page in refs)
            Guard(page>=6 && page<16 && Sector(page).SequenceEqual(expected.S[page]),"A stored sequence changed. Refresh the mouse.");
        SameMode(expected);
        if(expected.Mode!=1){
            ask(profile,0x10,1); Thread.Sleep(95);
            Guard(Mode()==1,"Onboard mode did not stay enabled. Refresh and try again.");
        }
        if(expected.Mode!=1 || Selected()!=n)ask(profile,0x30,0,(byte)n);
        Thread.Sleep(220);
        var now=expected.Copy();
        now.Mode=1;now.Current=n;
        SameMode(now);
        int period=ask(rate,0x10)[0];
        now.Rate=period>0?1000/period:0;
        SameMode(now);
        Guard(now.Rate==1000,"The slot switched but the mouse did not report 1,000 Hz. Refresh to verify the profile.");
        return now;
    }
    void Put(int n,ImageData snapshot,byte[] target){
        var original=snapshot.S[n];
        Guard(n>=0 && n<=15 && n!=6 && target.Length==255,"Refusing unknown memory address.");
        if(original.SequenceEqual(target))return;
        Identify();
        Guard(Sector(n).SequenceEqual(original),"The stored data changed during save. Refresh and check your backup.");
        SameMode(snapshot);
        ask(profile,0x60,0,(byte)n,0,0,0,255);
        for(int i=0;i<255;i+=16)ask(profile,0x70,ImageData.Slice(target,i,Math.Min(16,255-i)));
        ask(profile,0x80);
        Thread.Sleep(80);
        Guard(Sector(n).SequenceEqual(target),"The mouse did not return the expected bytes after the save. Check the backup before continuing.");
    }
    public ImageData Save(ImageData expected,ImageData plan,int n,string folder) {
        return Save(expected,plan,new[]{n},folder);
    }
    public ImageData Save(ImageData expected,ImageData plan,int[] slots,string folder) {
        Guard(slots!=null && slots.Length>=1 && slots.Length<=5,"Invalid save request. Choose one to five slots.");
        slots=slots.OrderBy(n=>n).ToArray();
        Guard(slots[0]>=1 && slots[slots.Length-1]<=5 && slots.Distinct().Count()==slots.Length,
              "Invalid save request. Choose each slot from 1 through 5 only once.");
        Guard(expected!=null && plan!=null && plan.Unit==expected.Unit,"Invalid save request.");
        expected.Verify();plan.Verify();
        Guard(plan.Mode==expected.Mode && plan.Current==expected.Current && plan.Firmware==expected.Firmware,"Snapshot identity or mode mismatch.");
        var dir=expected.S[0].ToArray();
        foreach(int n in slots){
            Guard(plan.S[n][0]==1,"Invalid save request.");
            ImageData.Clicks(plan.S[n]);
            dir[4*n-2]=plan.S[0][4*n-2];
        }
        ImageData.Seal(dir);
        Guard(dir.SequenceEqual(plan.S[0]) && (expected.Current==0 || plan.Enabled(expected.Current)),"Cannot change this slot's availability.");
        foreach(int n in Enumerable.Range(1,5).Except(slots))
            Guard(plan.S[n].SequenceEqual(expected.S[n]),"An unselected slot changed in the proposed save.");
        Guard(plan.S[6].SequenceEqual(expected.S[6]),"Cannot change the reserved sequence sector.");
        int[] extra=Enumerable.Range(7,9).Where(i=>!expected.S[i].SequenceEqual(plan.S[i])).ToArray();
        if(extra.Length!=0){
            var allowed=new HashSet<int>(expected.FreePages());
            var staged=new HashSet<int>();
            foreach(int n in slots)for(int j=0;j<32;j++){
                var b=ImageData.Button(plan.S[n],j);
                if(!ImageData.Macro(b))continue;
                var pages=new HashSet<int>();
                var code=MacroBank.Read(b,p=>plan.S[p],pages);
                if(!pages.Overlaps(extra))continue;
                Guard(code!=null && pages.IsSubsetOf(allowed),"Invalid sequence dependency in the proposed save.");
                staged.UnionWith(pages);
            }
            Guard(extra.All(p=>allowed.Contains(p)&&staged.Contains(p)&&ImageData.Crc(plan.S[p],253)==ImageData.Word(plan.S[p],253)),
                  "Undo the draft and check sequence storage.");
        }
        SameMouse(expected);
        var fresh=Read();
        Guard(fresh.Same(expected),"The mouse or its profiles changed. Refresh to load the current settings before saving.");
        if(plan.Same(expected))return fresh;
        Guard(fresh.Battery>=15 && fresh.Battery<=100,"Replace the AA battery before saving. The mouse did not report a safe charge level.");
        var path=fresh.Backup(folder,(slots.Length==1?"before-slot-":"before-slots-")+String.Join("-",slots));
        try {
            SameMode(fresh);
            foreach(int page in extra)Put(page,fresh,plan.S[page]);
            // Verify the whole staged bank before committing any profile pointers.
            foreach(int page in extra)
                Guard(Sector(page).SequenceEqual(plan.S[page]),"Sequence data changed during save.");
            foreach(int n in slots)Put(n,fresh,plan.S[n]);
            Put(0,fresh,plan.S[0]);
            // Reselecting resets the live DPI step. The UTF-16 name and CRC do not need a reload.
            int active=fresh.Current;
            bool activeIncluded=slots.Contains(active);
            bool reload=activeIncluded && Enumerable.Range(0,253).Any(i=>(i<160 || i>=208) && fresh.S[active][i]!=plan.S[active][i]);
            if(reload){
                Identify();
                SameMode(fresh);
                ask(profile,0x30,0,(byte)active);
            }
            Thread.Sleep(150);
            var read=Read();
            Guard(plan.Same(read),"Settings or mode differed after save.");
            Guard(!activeIncluded || read.Rate==1000,"The active profile did not report 1,000 Hz.");
            return read;
        } catch(Exception e) {
            throw new IOException("The save could not be fully verified. Some changes may have reached the mouse. Refresh before retrying.\n\n"+e.Message+"\n\nOriginal backup\n"+path,e);
        }
    }
}
}
