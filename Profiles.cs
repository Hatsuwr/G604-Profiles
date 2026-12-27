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
    public static byte[] Code(byte[] s,int off) {
        if(off<0||off>=255)return null;
        for(int i=off;i<s.Length && i-off<200;i+=3) {
            if(s[i]==255) {var v=Slice(s,off,i-off+1); return Sequences.Valid(v)?v:null;}
            if(s[i]!=0x40 && s[i]!=0x43 && s[i]!=0x44)break;
        }
        return null;
    }
    public byte[] Sequence(byte[] b) {
        if(b[0]!=0 || b[1]<6 || b[1]>=16)return null;
        return Code(S[b[1]],Word(b,2));
    }

    // Never change sectors in use. Do not overwrite G HUB's first macro sector.
    public int FreePage(){
        var used=new HashSet<int>(); bool foreign=false;
        for(int i=1;i<=5;i++)for(int j=0;j<32;j++){
            var b=Button(S[i],j);
            if(Macro(b)){used.Add(Page(b)); if(Sequence(b)==null)foreign=true;}
        }
        for(int p=7;p<16;p++) if(!used.Contains(p) && S[p].All(x=>x==255))return p;
        if(!foreign)for(int p=7;p<16;p++){
            if(used.Contains(p))continue;
            int off=0;
            while(off<253 && S[p][off]!=255) {
                var code=Code(S[p],off); if(code==null)break; off+=code.Length;
            }
            if(off>0 && off<=253 && S[p].Skip(off).All(x=>x==255))return p;
        }
        throw new InvalidDataException("No free sequence storage was found. Other slots and unknown macro data have been protected.");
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
                // Unknown instructions may jump to other sectors in the macro bank.
                int page=ImageData.Page(b);
                ImageData.Check(page>=6 && page<16 && ImageData.Word(b,2)<255 &&
                    Enumerable.Range(6,10).All(k=>live.S[k].SequenceEqual(src.S[k])),
                    "This profile uses a macro that cannot be moved safely.");
                continue;
            }
            var existing=live.Sequence(b);
            if(existing==null || !existing.SequenceEqual(code))seq.Add(i,code);
        }
        P=p;Extra=seq;
    }

    public ImageData Plan(ImageData live) {
        var next=live.Copy();
        var p=P.ToArray();
        p[0]=1; // 1 ms over LIGHTSPEED
        int n=Number;
        ImageData.Check(Enabled || live.Current!=n,"Activate a different slot before disabling this one.");
        next.S[0][4*n-2]=(byte)(Enabled?1:0); ImageData.Seal(next.S[0]);
        bool sequenceChanged=false;
        foreach(var item in Extra){
            ImageData.Check(item.Key>=0 && item.Key<32 && item.Value!=null && Sequences.Valid(item.Value),"Invalid key sequence.");
            var original=ImageData.Button(live.S[n],item.Key);
            var previous=live.Sequence(original);
            if(previous!=null && previous.SequenceEqual(item.Value))Array.Copy(original,0,p,32+4*item.Key,4);
            else sequenceChanged=true;
        }
        if(sequenceChanged){
            int page=live.FreePage(),pos=0;
            var bank=Enumerable.Repeat((byte)255,255).ToArray();
            var offsets=new Dictionary<string,int>();
            for(int i=0;i<32;i++){
                byte[] code;
                if(!Extra.TryGetValue(i,out code))code=live.Sequence(ImageData.Button(p,i));
                if(code==null)continue;
                ImageData.Check(Sequences.Valid(code),"Invalid key sequence.");
                string k=Convert.ToBase64String(code); int off;
                if(!offsets.TryGetValue(k,out off)){
                    ImageData.Check(pos+code.Length<=253,"These key sequences need more than 253 bytes. Shorten the sequences and try again.");
                    off=pos; offsets.Add(k,pos); Array.Copy(code,0,bank,pos,code.Length); pos+=code.Length;
                }
                Array.Copy(new byte[]{0,(byte)page,0,(byte)off},0,p,32+4*i,4);
            }
            next.S[page]=bank;
        }
        ImageData.Seal(p); next.S[n]=p; ImageData.Clicks(p); next.Verify();
        return next;
    }
}
}
