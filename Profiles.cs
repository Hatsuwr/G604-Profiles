using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace G604 {
internal sealed class ImageData {
    public byte[][] S;
    public string Unit, Firmware;
    public int Mode, Current, Rate, Battery;
    public static void Check(bool ok,string message) { if (!ok) throw new InvalidDataException(message); }
    public static byte[] Slice(byte[] a,int start,int len) { var x = new byte[len]; Buffer.BlockCopy(a,start,x,0,len); return x; }
    public static int Word(byte[] a,int i) { return (a[i]<<8)|a[i+1]; }
    public static ushort Crc(byte[] a,int count) {
        int v=65535;
        for(int i=0;i<count;i++){
            v^=a[i]<<8;
            for(int j=0;j<8;j++) v=((v<<1)^((v&32768)!=0?0x1021:0))&65535;
        }
        return (ushort)v;
    }
    public static void Seal(byte[] a) { int c=Crc(a,253); a[253]=(byte)(c>>8); a[254]=(byte)c; }
    public static int[] Dpis(byte[] p) { return Enumerable.Range(0,5).Select(i=>p[3+2*i]+256*p[4+2*i]).ToArray(); }
    public static string Name(byte[] p) { return Encoding.Unicode.GetString(p,160,48).TrimEnd('\0','\uffff'); }
    public static byte[] Button(byte[] p,int i) { return Slice(p,32+4*i,4); }
    public static bool Macro(byte[] b){ return b[0]<32; }
    public static int Page(byte[] b){ return Word(b,0)&4095; }
    public bool Enabled(int n) { return S[0][(n-1)*4+2]==1; }
    public string Label(int n){ string t=Name(S[n]); return t.Length==0?"Profile "+n:t; }
    public static void VerifySlot(byte[] p){
        Check(p.Length==255 && Crc(p,253)==Word(p,253),"Profile checksum failed. Refresh before making changes.");
        Check(new byte[]{1,2,4,8}.Contains(p[0]),"The saved report rate was not recognized.");
        int[] d=Dpis(p);
        Check(d[0]>0 && p[1]<5 && p[2]<5 && d[p[1]]!=0 && d[p[2]]!=0,"The profile has invalid DPI references.");
        Check(d.All(x=>x==0||(x>=100 && x<=25600 && x%50==0)),"Unrecognized DPI step.");
        Check(!Name(p).Any(ch=>char.IsControl(ch)||ch=='\uffff'),"Unrecognized profile name.");
    }
    public static void Clicks(byte[] p) {
        bool left=false,right=false;
        for(int i=0;i<15;i++) {
            var a=Button(p,i);
            left |= a.SequenceEqual(new byte[]{128,1,0,1});
            right |= a.SequenceEqual(new byte[]{128,1,0,2});
        }
        Check(left&&right,"Keep both a left click and a right click on the standard layer.");
    }
    public void Verify(){
        Check(S!=null && S.Length==16 && S.All(a=>a!=null && a.Length==255),"Expected 16 complete G604 sectors.");
        Check(Crc(S[0],253)==Word(S[0],253) && Word(S[0],20)==65535,"The profile directory is damaged or unsupported. No write is allowed.");
        for(int n=1;n<=5;n++){
            Check(Word(S[0],(n-1)*4)==n && S[0][n*4-2]<2,"Unexpected profile directory layout.");
            VerifySlot(S[n]);
        }
        Check(Enumerable.Range(1,5).Any(Enabled),"Keep at least one slot enabled.");
        Check((Mode==1 && Current>=1 && Current<=5 && Enabled(Current)) || (Mode==2 && Current==0),"Unexpected active profile. Refresh and retry.");
    }
    public ImageData Copy() {
        var x=(ImageData)MemberwiseClone(); x.S=S.Select(a=>a.ToArray()).ToArray(); return x;
    }
    public bool Same(ImageData b){
        return Unit==b.Unit && Firmware==b.Firmware && Mode==b.Mode && Current==b.Current && Enumerable.Range(0,16).All(i=>S[i].SequenceEqual(b.S[i]));
    }
    public byte[] Sequence(byte[] b) {
        return MacroBank.Read(b,p=>S[p]);
    }
    internal void CheckOpaque(ImageData target,byte[] binding){
        // Unknown instructions may jump to other sectors in the macro bank.
        int page=Page(binding);
        Check(page>=6 && page<16 && Word(binding,2)<255 &&
            Enumerable.Range(6,10).All(k=>target.S[k].SequenceEqual(S[k])),
            "This profile uses a macro that cannot be moved safely.");
    }
    // Follow references even from disabled slots and the inactive G-Shift layer.
    internal int[] FreePages(){
        var used=new HashSet<int>(); bool foreign=false;
        for(int i=1;i<=5;i++)for(int j=0;j<32;j++){
            var b=Button(S[i],j);
            if(!Macro(b))continue;
            used.Add(Page(b));
            if(MacroBank.Read(b,p=>S[p],used)==null)foreign=true;
        }
        var empty=new List<int>();var reusable=new List<int>();
        for(int p=7;p<16;p++){
            if(used.Contains(p))continue;
            if(S[p].All(x=>x==255))empty.Add(p);
            else if(!foreign && MacroBank.Reusable(S[p]))reusable.Add(p);
        }
        return empty.Concat(reusable).ToArray();
    }
    public int FreePage(){
        var free=FreePages();
        Check(free.Length!=0,MacroBank.NoSpace);
        return free[0];
    }
    public string Backup(string folder,string tag) {
        Verify();
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+tag+"-"+Guid.NewGuid().ToString("N").Substring(0,5)+".g604");
        SaveFile(path);
        return path;
    }
    public void SaveFile(string file) {
        Verify();
        using(var mem=new MemoryStream())using(var w=new BinaryWriter(mem)){
            w.Write(Encoding.ASCII.GetBytes("G604v1\r\n")); w.Write(Unit); w.Write(Firmware);
            w.Write((byte)Mode); w.Write((byte)Current); foreach(var s in S) w.Write(s);
            var d=mem.ToArray();w.Write(Crc(d,d.Length));w.Flush();
            using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {mem.Position=0;mem.CopyTo(f);f.Flush(true);}
        }
        Check(Same(Load(file)),"The saved backup did not verify.");
    }
    public static ImageData Load(string file){
        Check(new FileInfo(file).Length<=4500,"Not a G604 profile backup.");
        var d=File.ReadAllBytes(file);
        Check(d.Length>4080 && BitConverter.ToUInt16(d,d.Length-2)==Crc(d,d.Length-2),"Backup checksum failed.");
        using(var r=new BinaryReader(new MemoryStream(d))){
            Check(Encoding.ASCII.GetString(r.ReadBytes(8))=="G604v1\r\n","Unknown backup format.");
            var x=new ImageData{Unit=r.ReadString(),Firmware=r.ReadString(),Mode=r.ReadByte(),Current=r.ReadByte()};
            x.S=Enumerable.Range(0,16).Select(i=>r.ReadBytes(255)).ToArray();
            Check(r.BaseStream.Position==d.Length-2,"Incorrect backup size."); x.Verify(); return x;
        }
    }
}

// G604 macro format 1. Raw commands live only in unreferenced sectors until
// the complete chain is verified and the profile's pointers are committed.
internal sealed class MacroBank {
    internal const int Payload=253, MaxCodeBytes=10*Payload;
    internal const string NoSpace="Not enough free sequence storage. Shorten a sequence or remove unused assignments and save first.";
    const int Jump=0x60, End=0xff, JumpSize=5;
    readonly int[] available;
    readonly Dictionary<string,byte[]> locations=new Dictionary<string,byte[]>();
    readonly Dictionary<int,byte[]> output=new Dictionary<int,byte[]>();
    int index=-1, at=0;
    int Remaining { get { return index<0?0:Payload-at; } }
    internal MacroBank(int[] pages){available=pages;}

    // The high bits encode command length. Never interpret a delay operand
    // (including FF or 60) as an instruction.
    static int Size(byte op){return op<32?1:op<64?2:op<96?3:op<128?5:0;}
    internal static byte[] Read(byte[] binding,Func<int,byte[]> read,ISet<int> used=null){
        if(binding[0]!=0)return null;
        int page=binding[1], offset=ImageData.Word(binding,2), visited=0;
        var code=new List<byte>();
        bool intact=true;
        while(page>=6 && page<16 && offset<Payload && (visited&(1<<page))==0){
            visited|=1<<page;
            if(used!=null)used.Add(page);
            var data=read(page);
            if(data==null||data.Length!=255)return null;
            // Some G HUB and earlier editor pages use erased trailer bytes.
            // Still walk a damaged page to protect any continuations it names.
            int trailer=ImageData.Word(data,Payload);
            if(trailer!=65535 && trailer!=ImageData.Crc(data,Payload))intact=false;
            while(true){
                if(offset>=Payload)return null;
                byte op=data[offset];
                if(op==End){
                    code.Add(op);
                    var bytes=code.ToArray();
                    return intact && Sequences.Valid(bytes)?bytes:null;
                }
                int size=Size(op);
                if(size==0 || offset+size>Payload)return null;
                if(op==Jump){
                    if(data[offset+1]!=0)return null;
                    page=data[offset+2];offset=ImageData.Word(data,offset+3);
                    break;
                }
                for(int j=0;j<size;j++)code.Add(data[offset++]);
            }
        }
        return null;
    }

    // Older builds left erased trailers on complete single-page sequences.
    // New pages also carry a checksum so unreferenced continuation fragments
    // can be recycled without following a stale jump into another slot.
    internal static bool Reusable(byte[] data){
        bool sealedPage=ImageData.Crc(data,Payload)==ImageData.Word(data,Payload);
        if(!sealedPage && ImageData.Word(data,Payload)!=65535)return false;
        int pos=0;
        while(pos<Payload && data[pos]!=End){
            int start=pos;
            while(pos<Payload && data[pos]!=End){
                byte op=data[pos];
                if(op==Jump){
                    return sealedPage && pos+JumpSize<=Payload && data[pos+1]==0 &&
                        data[pos+2]>=7 && data[pos+2]<16 && ImageData.Word(data,pos+3)==0 &&
                        data.Skip(pos+JumpSize).Take(Payload-pos-JumpSize).All(x=>x==255);
                }
                if(op!=0x40 && op!=0x43 && op!=0x44 && op!=1 && op!=2)return false;
                pos+=Size(op);
            }
            if(pos>=Payload)return false;
            pos++;
            if(!sealedPage && !Sequences.Valid(ImageData.Slice(data,start,pos-start)))return false;
        }
        return pos>0 && data.Skip(pos).Take(Payload-pos).All(x=>x==255);
    }

    void Open(){
        if(++index>=available.Length)throw new InvalidDataException(NoSpace);
        output.Add(available[index],Enumerable.Repeat((byte)255,255).ToArray());
        at=0;
    }
    internal byte[] Place(byte[] code){
        string key=Convert.ToBase64String(code);
        byte[] existing;
        if(locations.TryGetValue(key,out existing))return existing;
        // Start a chain only when a command and its continuation both fit.
        if(Remaining<Math.Min(code.Length,3+JumpSize))Open();
        var pointer=new byte[]{0,(byte)available[index],0,(byte)at};
        for(int i=0;i<code.Length;){
            int size=code[i]==End?1:Size(code[i]);
            ImageData.Check(size>0 && i+size<=code.Length,"Invalid sequence instruction.");
            if(code.Length-i>Remaining && size+JumpSize>Remaining){
                var from=output[available[index]];int end=at;
                Open();
                new byte[]{Jump,0,(byte)available[index],0,0}.CopyTo(from,end);
            }
            Array.Copy(code,i,output[available[index]],at,size);
            at+=size;i+=size;
        }
        locations.Add(key,pointer);
        return pointer;
    }
    internal void Commit(ImageData target){
        foreach(var kv in output){ImageData.Seal(kv.Value);target.S[kv.Key]=kv.Value;}
    }
}

// Allocate once for the entire selection. Every live reference, including
// disabled profiles and both layers, must remain usable until the last write.
internal static class RestorePlan {
    public static ImageData Create(ImageData live,ProfileBackup source,int[] slots){
        live.Verify();
        ImageData.Check(slots!=null && slots.Length>0 && slots.Length<=5 &&
            slots.Distinct().Count()==slots.Length && slots.All(n=>source.Slots.Contains(n)),
            "Choose profiles that are present in this backup.");
        var src=source.Image;
        ImageData.Check(live.Unit==src.Unit && live.Firmware==src.Firmware,"Choose a backup from this G604 and firmware.");
        var next=live.Copy();
        var existing=new Dictionary<string,byte[]>();
        for(int n=1;n<=5;n++)for(int j=0;j<32;j++){
            var pointer=ImageData.Button(live.S[n],j);
            if(!ImageData.Macro(pointer))continue;
            var code=live.Sequence(pointer);
            if(code!=null)existing[Convert.ToBase64String(code)]=pointer;
        }
        var bank=new MacroBank(live.FreePages());
        foreach(int n in slots.OrderBy(i=>i)){
            ImageData.Check(n!=live.Current || src.Enabled(n),
                "This backup disables the active profile in slot "+n+". Activate a different slot or deselect slot "+n+".");
            var p=next.S[n]=src.S[n].ToArray();
            ImageData.VerifySlot(p); ImageData.Clicks(p);
            next.S[0][4*n-2]=(byte)(src.Enabled(n)?1:0);
            p[0]=1;
            for(int j=0;j<32;j++){
                var b=ImageData.Button(p,j);
                if(!ImageData.Macro(b))continue;
                var code=src.Sequence(b);
                if(code==null)continue; // Validate opaque pointers against the final bank below.
                // Keep unchanged bindings at their current addresses, even
                // when the same sequence occurs at several locations.
                var target=ImageData.Button(live.S[n],j);
                var old=live.Sequence(target);
                if((old==null || !code.SequenceEqual(old)) &&
                   !existing.TryGetValue(Convert.ToBase64String(code),out target))
                    target=bank.Place(code);
                target.CopyTo(p,32+4*j);
            }
            ImageData.Seal(p);
        }
        ImageData.Seal(next.S[0]);
        bank.Commit(next);
        next.Verify();
        foreach(int n in slots)for(int j=0;j<32;j++){
            var b=ImageData.Button(src.S[n],j);
            if(!ImageData.Macro(b))continue;
            var code=src.Sequence(b);
            if(code==null){
                src.CheckOpaque(live,b);
                src.CheckOpaque(next,b);
            }else{
                var check=next.Sequence(ImageData.Button(next.S[n],j));
                ImageData.Check(check!=null && check.SequenceEqual(code),"Cannot safely restore the sequence in slot "+n+".");
            }
        }
        return next;
    }
}

internal sealed class Draft {
    public readonly int Number;
    public byte[] P;
    public bool Enabled;
    public Dictionary<int,byte[]> Extra=new Dictionary<int,byte[]>();
    public Draft(ImageData live,int n) { Number=n; P=live.S[n].ToArray(); Enabled=live.Enabled(n); }
    public void Set(int j,byte[] b){ Array.Copy(b,0,P,32+4*j,4); Extra.Remove(j); }
    public void Import(ImageData live,ImageData src,int slot) {
        ImageData.Check(live.Unit==src.Unit && live.Firmware==src.Firmware,"Choose a backup from this G604 and firmware.");
        var p=src.S[slot].ToArray();
        var seq=new Dictionary<int,byte[]>();
        for(int i=0;i<32;i++){
            var b=ImageData.Button(p,i);
            if(!ImageData.Macro(b))continue;
            var code=src.Sequence(b);
            if(code==null){
                src.CheckOpaque(live,b);
                continue;
            }
            var existing=live.Sequence(b);
            if(existing==null || !existing.SequenceEqual(code))seq.Add(i,code);
        }
        P=p;Extra=seq;
    }

    // Try to keep a slot together. If space is tight, leave unchanged
    // sequences at their existing addresses and stage just the changed ones.
    void Pack(ImageData live,byte[] p,ImageData next,int[] free){
        var changed=new Dictionary<int,byte[]>();
        foreach(var item in Extra){
            ImageData.Check(item.Key>=0 && item.Key<32 && Sequences.Valid(item.Value),"Invalid key sequence.");
            var original=ImageData.Button(live.S[Number],item.Key);
            var previous=live.Sequence(original);
            if(previous!=null && previous.SequenceEqual(item.Value))Array.Copy(original,0,p,32+4*item.Key,4);
            else changed.Add(item.Key,item.Value);
        }
        if(changed.Count==0)return;
        var all=new Dictionary<int,byte[]>(changed);
        // A restore can introduce pointers to otherwise free pages if their
        // contents still match the backup. Keep those pages out of both plans.
        var preserved=new HashSet<int>();
        for(int i=0;i<32;i++){
            if(changed.ContainsKey(i))continue;
            var binding=ImageData.Button(p,i);
            if(!ImageData.Macro(binding))continue;
            preserved.Add(ImageData.Page(binding));
            var old=MacroBank.Read(binding,k=>live.S[k],preserved);
            if(old!=null)all.Add(i,old);
        }
        free=free.Where(page=>!preserved.Contains(page)).ToArray();
        var targets=new Dictionary<int,byte[]>();
        var bank=new MacroBank(free);
        try{
            foreach(int i in all.Keys.OrderBy(i=>i))targets[i]=bank.Place(all[i]);
        }catch(InvalidDataException){
            if(all.Count==changed.Count)throw;
            bank=new MacroBank(free);targets.Clear();
            foreach(int i in changed.Keys.OrderBy(i=>i))targets[i]=bank.Place(changed[i]);
        }
        if(next==null)return; // the assignment editor only needs a capacity check
        bank.Commit(next);
        foreach(var item in targets)item.Value.CopyTo(p,32+4*item.Key);
        foreach(var item in all){
            var check=next.Sequence(ImageData.Button(p,item.Key));
            ImageData.Check(check!=null && check.SequenceEqual(item.Value),"Sequence readback failed during planning.");
        }
    }
    internal Func<byte[],string> CheckSpace(ImageData live,int input){
        Draft test=null;
        int[] free=null;
        return code=>{
            try{
                if(test==null){
                    free=live.FreePages();
                    test=new Draft(live,Number){Extra=new Dictionary<int,byte[]>(Extra)};
                }
                test.Extra[input]=code;
                test.Pack(live,P.ToArray(),null,free);
                return null;
            }catch(InvalidDataException ex){return ex.Message;}
        };
    }

    public ImageData Plan(ImageData live) {
        var next=live.Copy();
        var p=P.ToArray();
        p[0]=1; // 1 ms over LIGHTSPEED
        int n=Number;
        ImageData.Check(Enabled || live.Current!=n,"Activate a different slot before disabling this one.");
        next.S[0][4*n-2]=(byte)(Enabled?1:0); ImageData.Seal(next.S[0]);
        if(Extra.Count!=0)Pack(live,p,next,live.FreePages());
        ImageData.Seal(p); next.S[n]=p; ImageData.Clicks(p); next.Verify();
        return next;
    }
}
}
