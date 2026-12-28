using System;
using System.IO;
using System.Linq;
using System.Text;

namespace G604 {
// v1 is the existing full device snapshot. A partial v2 file contains only
// its selected slots and their sequences, even when slots share a macro page.
internal sealed class ProfileBackup {
    const string Header="G604v2\r\n";
    const string Invalid="Invalid or incomplete G604 profile backup.";
    static readonly int[] All=Enumerable.Range(1,5).ToArray();
    public readonly ImageData Image;
    public readonly int[] Slots;

    ProfileBackup(ImageData image,int[] slots){Image=image;Slots=slots;}
    static byte Mask(int[] slots){
        ImageData.Check(slots!=null && slots.Length>0 && slots.Length<=5 &&
            slots.All(n=>n>=1 && n<=5) && slots.Distinct().Count()==slots.Length,
            "Select one or more distinct profiles from slots 1 through 5.");
        return (byte)slots.Sum(n=>1<<(n-1));
    }

    // Only included profiles are valid restore sources. The active profile
    // and other settings of the live device never come from a partial file.
    static ImageData Empty(string unit,string firmware){
        ImageData.Check(new[]{unit,firmware}.All(id=>!String.IsNullOrWhiteSpace(id) &&
            id.Length<128 && id.All(c=>c>=32 && c<=126)),Invalid);
        return new ImageData{Unit=unit,Firmware=firmware,
            S=Enumerable.Range(0,16).Select(i=>Enumerable.Repeat((byte)255,255).ToArray()).ToArray()};
    }
    // These two short ASCII identifiers always have a single-byte length.
    static string ReadId(BinaryReader r){
        int length=r.ReadByte();
        ImageData.Check(length>0 && length<128 && r.BaseStream.Position+length<=r.BaseStream.Length-3,Invalid);
        var bytes=r.ReadBytes(length);
        ImageData.Check(bytes.All(b=>b<128),Invalid);
        return Encoding.ASCII.GetString(bytes);
    }
    static ImageData Extract(ImageData src,int[] slots){
        var selected=Empty(src.Unit,src.Firmware);
        // These are file-local addresses. The restore planner allocates
        // separate free pages on the destination mouse.
        var bank=new MacroBank(Enumerable.Range(6,10).ToArray());
        foreach(int n in slots){
            selected.S[0][n*4-2]=(byte)(src.Enabled(n)?1:0);
            var p=selected.S[n]=src.S[n].ToArray();
            for(int i=0;i<32;i++){
                var b=ImageData.Button(p,i);
                if(!ImageData.Macro(b))continue;
                var code=src.Sequence(b);
                ImageData.Check(code!=null,"Slot "+n+" has an unrecognized macro. Back up all five profiles to preserve it.");
                bank.Place(code).CopyTo(p,32+4*i);
            }
            ImageData.Seal(p);
        }
        bank.Commit(selected);
        foreach(int n in slots)for(int i=0;i<32;i++){
            var b=ImageData.Button(src.S[n],i);
            if(!ImageData.Macro(b))continue;
            var check=selected.Sequence(ImageData.Button(selected.S[n],i));
            ImageData.Check(check!=null && check.SequenceEqual(src.Sequence(b)),"Could not verify the selected sequences.");
        }
        return selected;
    }

    public static void SaveAs(ImageData image,int[] slots,string file,bool replace){
        byte mask=Mask(slots);
        file=Path.GetFullPath(file);
        ImageData.Check(String.Equals(Path.GetExtension(file),".g604",StringComparison.OrdinalIgnoreCase),
            "Use the .g604 extension for a profile backup.");
        // Verify the new file in the same directory before replacing a previous
        // backup. Move refuses to overwrite an unexpected new destination.
        var temp=Path.Combine(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".tmp");
        try{
            if(slots.Length==5)image.SaveFile(temp);
            else SavePartial(image,slots.OrderBy(n=>n).ToArray(),mask,temp);
            if(replace && File.Exists(file))File.Replace(temp,file,null);
            else File.Move(temp,file);
        }finally{
            if(File.Exists(temp))File.Delete(temp);
        }
    }

    static void SavePartial(ImageData image,int[] slots,byte mask,string file){
        image.Verify();
        var selected=Extract(image,slots);
        using(var mem=new MemoryStream())using(var w=new BinaryWriter(mem)){
            w.Write(Encoding.ASCII.GetBytes(Header)); w.Write(selected.Unit); w.Write(selected.Firmware);
            w.Write(mask);
            foreach(int n in slots){w.Write(selected.Enabled(n));w.Write(selected.S[n]);}
            foreach(var page in selected.S.Skip(6).TakeWhile(p=>p.Any(b=>b!=255)))w.Write(page);
            var data=mem.ToArray(); w.Write(ImageData.Crc(data,data.Length)); w.Flush();
            using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                mem.Position=0; mem.CopyTo(f); f.Flush(true);
            }
        }
        var saved=Load(file);
        ImageData.Check(slots.SequenceEqual(saved.Slots) && selected.Same(saved.Image),"The saved backup did not verify.");
    }

    public static ProfileBackup Load(string file){
        using(var f=File.OpenRead(file))using(var r=new BinaryReader(f,Encoding.UTF8)){
            ImageData.Check(f.Length>=271 && f.Length<=4500,Invalid);
            var header=Encoding.ASCII.GetString(r.ReadBytes(8));
            if(header=="G604v1\r\n")return new ProfileBackup(ImageData.Load(file),All.ToArray());
            ImageData.Check(header==Header,"Unknown backup format.");
            f.Position=0;
            var data=r.ReadBytes((int)f.Length-2);
            ImageData.Check(r.ReadUInt16()==ImageData.Crc(data,data.Length),"Backup checksum failed.");
            f.Position=8;
            var image=Empty(ReadId(r),ReadId(r));
            int mask=r.ReadByte();
            ImageData.Check(mask>0 && mask<31,Invalid);
            var slots=All.Where(n=>(mask&(1<<(n-1)))!=0).ToArray();
            long pages=data.Length-f.Position-256*slots.Length;
            ImageData.Check(pages>=0 && pages<=2550 && pages%255==0,Invalid);
            foreach(int n in slots){
                byte enabled=r.ReadByte();
                ImageData.Check(enabled<=1,Invalid);
                image.S[0][n*4-2]=enabled;
                image.S[n]=r.ReadBytes(255);
                ImageData.VerifySlot(image.S[n]);
            }
            for(int p=6;p<6+pages/255;p++){
                image.S[p]=r.ReadBytes(255);
                ImageData.Check(image.S[p].Any(b=>b!=255) &&
                    ImageData.Crc(image.S[p],253)==ImageData.Word(image.S[p],253),Invalid);
            }
            // Repacking rejects dangling pointers and unrelated macro data.
            ImageData.Check(Extract(image,slots).Same(image),Invalid);
            return new ProfileBackup(image,slots);
        }
    }
}
}
