// Offline test target. Compile with Device.cs, Profiles.cs and Sequences.cs.
// No HID library, transport, interactive windows, services or hardware requests.
using System;
using System.Text;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Key = System.Windows.Input.Key;

namespace G604 {
internal static class MockTest {
    static int passed, failed;
    static byte[] fixture;
    static string root;
    static string folder;
    static void Expect(bool ok,string why){ if(!ok) throw new Exception(why); }
    static void Test(string what,Action action) {
        folder=Path.Combine(root,(passed+failed+1).ToString("D3"));
        try {action(); Console.WriteLine("PASS "+what);passed++;}
        catch(Exception e){failed++;Console.WriteLine("FAIL "+what+" -- "+e);}
    }
    static T Fails<T>(Action action,string part) where T:Exception {
        try {action();}
        catch(T ex){Expect(ex.ToString().IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0,"Unexpected error: "+ex);return ex;}
        throw new Exception("Expected rejection: "+part);
    }
    static void Guarded(Action a,string part){Fails<InvalidDataException>(a,part);}
    static ushort Crc(byte[] bytes,int n) {
        int crc=65535;
        for(int i=0;i<n;i++){
            int t=(crc>>8)^bytes[i];
            t^=t>>4;
            crc=((crc<<8)^(t<<12)^(t<<5)^t)&65535;
        }
        return (ushort)crc;
    }
    static void Seal(byte[] p){int c=Crc(p,253);p[253]=(byte)(c>>8);p[254]=(byte)c;}
    static void Name(byte[] p,string text){Array.Clear(p,160,48);Encoding.Unicode.GetBytes(text).CopyTo(p,160);Seal(p);}
    static byte[] Tap(int key){return new byte[]{67,0,(byte)key,64,0,50,68,0,(byte)key,255};}
    static byte[] LongSequence(int key){
        // 41 taps occupy 493 bytes. The first gap spans two delay instructions.
        var code=new List<byte>();
        for(int i=0;i<41;i++){
            if(i==1)code.AddRange(new byte[]{0x40,255,255,0x40,0,2});
            else if(i>1)code.AddRange(new byte[]{0x40,0,(byte)i});
            var tap=Tap(key+i%3);tap[5]=(byte)(90-i);
            code.AddRange(tap.Take(9));
        }
        code.Add(255);return code.ToArray();
    }
    static string[] Files(){return Directory.Exists(folder)?Directory.GetFiles(folder,"*.g604"):new string[0];}

    class Mouse {
        public readonly byte[][] s=Enumerable.Range(0,16).Select(i=>fixture.Skip(i*255).Take(255).ToArray()).ToArray();
        public byte mode=2,selected=1,unit=0x54,version=0x14,model=0x85,format=3;
        public bool ignoreMode,ignoreSelect,overlap;
        public int reads,writeCalls;
        public List<int> committed=new List<int>(),started=new List<int>();
        public List<string> runtime=new List<string>();
        public int sector=-1,pos;
        readonly byte[] stage=new byte[255];
        public Action<int,byte[]> before,after;
        public Device Open(){return new Device(Reply);}
        public void Clean(){Expect(writeCalls==0&&runtime.Count==0&&committed.Count==0,"unexpected write");}
        public void Enable(int n){s[0][4*n-2]=1;Seal(s[0]);}
        public byte[] Reply(byte ix,byte op,params byte[] p){
            var r=new byte[16];
            if(ix==0 && op==0 && p.Length==2){
                switch(p[0]*256+p[1]){case 0x1000:r[0]=6;break;case 3:r[0]=2;break;case 0x8100:r[0]=9;break;case 0x8060:r[0]=7;break;default:throw new Exception("Unknown feature lookup");}
            } else if(ix==2 && op==0){
                new byte[]{3,unit,1,2,3,0,0,0xb0,0x24,0x40,model,0,0}.CopyTo(r,0);
            } else if(ix==2 && op==16 && p.Length==1 && p[0]<3) {
                if(p[0]==0)new byte[]{0,77,80,77,0x21,1,0,version}.CopyTo(r,0);else r[0]=p[0];
            }
            else if(ix==6 && op==0){r[0]=90;}
            else if(ix==7 && op==16){r[0]=1;}
            else if(ix==9){
                if(before!=null)before(op,p);
                switch(op) {
                case 0:new byte[]{1,format,1,5,1,16,16,0,255,10,4}.CopyTo(r,0);break;
                case 0x20:r[0]=mode;break;
                case 0x40:Expect(mode==1,"read current outside onboard mode");r[1]=selected;break;
                case 0x10:
                    Expect(p.Length==1&&p[0]==1,"invalid mode packet");
                    runtime.Add("mode "+p[0]);
                    if(!ignoreMode)mode=p[0];break;
                case 0x30:
                    Expect(mode==1 && p.Length==2 && p[0]==0 && p[1]>=1 && p[1]<=5 && s[0][4*p[1]-2]==1,"invalid slot select");
                    runtime.Add("select "+p[1]);if(!ignoreSelect)selected=p[1];break;
                case 0x50:
                    Expect(p.Length==4&&p[0]==0&&p[1]<16&&p[2]==0&&p[3]<=239,"invalid sector read");
                    Array.Copy(s[p[1]],p[3],r,0,16);reads++;
                    if(overlap&&p[3]==239)r[0]^=1;
                    break;
                case 0x60:
                    Expect(sector==-1&&p.Length==6&&p[0]==0&&p[1]<16&&p[1]!=6&&p[2]==0&&p[3]==0&&p[4]==0&&p[5]==255,"invalid write start");
                    Expect(Files().Length>0,"missing backup before flash write");
                    sector=p[1];started.Add(sector);pos=0;writeCalls++;break;
                case 0x70:
                    Expect(sector!=-1&&pos<255&&p.Length==Math.Min(16,255-pos),"invalid data chunk");
                    Array.Copy(p,0,stage,pos,p.Length);pos+=p.Length;writeCalls++;break;
                case 0x80:
                    Expect(p.Length==0&&pos==255&&sector!=-1,"invalid commit");
                    if(sector<=5)Expect(Crc(stage,253)==stage[253]*256+stage[254],"bad outgoing CRC");
                    s[sector]=stage.ToArray();committed.Add(sector);sector=-1;writeCalls++;break;
                default:throw new Exception("Unsupported profile operation "+op);
                }
                if(after!=null)after(op,p);
            } else throw new Exception("Unexpected feature or operation");
            return r;
        }
    }
    static Draft Edit(ImageData x,int n,bool sequence) {
        var d=new Draft(x,n){Enabled=true};
        Name(d.P,"Work "+n);
        d.P[1]=2;d.P[2]=0;d.P[5]=0x84;d.P[6]=3;
        d.Set(5,new byte[]{128,2,1,43});
        if(sequence){d.Extra[7]=Tap(4);d.Extra[16+7]=Tap(4);d.Extra[8]=Tap(5);}
        return d;
    }
    static void VerifyBefore(ImageData x){
        Expect(Files().Length==1,"one backup expected");
        Expect(ImageData.Load(Files()[0]).Same(x),"before-image differs");
    }
    static void VerifyOrder(Mouse m,params int[] pages){
        Expect(m.started.SequenceEqual(pages)&&m.committed.SequenceEqual(pages),"wrong order "+string.Join(",",m.committed));
        Expect(m.writeCalls==18*pages.Length,"wrong number of write packets");
    }
    // A distinct mock extension keeps the normal device workflows unable to
    // resolve the DPI feature. They fail immediately on any sensor request.
    sealed class Sensor {
        internal readonly Mouse mouse=new Mouse();
        internal byte index=12;
        internal int lookups,samples,other;
        internal byte[] reply=new byte[16];
        internal void Set(int value){
            reply[1]=(byte)(value>>8);reply[2]=(byte)(value&255);
        }
        internal byte[] Exchange(byte ix,byte op,params byte[] p){
            if(ix==0 && op==0 && p.SequenceEqual(new byte[]{0x22,0x01})){
                lookups++;
                var feature=new byte[16];feature[0]=index;return feature;
            }
            if(ix==index && ix!=0){
                Expect(op==0x20 && p.SequenceEqual(new byte[]{0}),"unexpected DPI command");
                samples++;return reply;
            }
            other++;return mouse.Reply(ix,op,p);
        }
    }
    static void MonitorTests(){
        Test("DPI changes use exactly one read per sample and no profile traffic",delegate{
            var sensor=new Sensor{index=11};
            var d=new Device(sensor.Exchange);var snapshot=d.Read();var original=snapshot.Copy();
            int reads=sensor.mouse.reads;
            Expect(sensor.lookups==0 && sensor.samples==0,"reader started without request");
            var sample=d.OpenDpiReader(snapshot);
            Expect(sensor.lookups==1 && sensor.samples==0,"DPI feature was not resolved exactly once at open");
            int other=sensor.other,count=0;
            sensor.reply[3]=3;sensor.reply[4]=32; // Default is 800. Current varies.
            foreach(int value in new[]{1600,800,400,100,150,900,1300,25550,25600,1600}){
                sensor.Set(value);
                Expect(sample()==value,"incorrect live sensitivity");
                Expect(sensor.samples==++count && sensor.lookups==1 && sensor.other==other,"unexpected extra commands");
            }
            Expect(sensor.mouse.reads==reads && snapshot.Same(original),"slot data changed or was re-read");
            sensor.mouse.Clean();
        });
        Test("DPI monitor rejects malformed packets and out-of-range sensitivity",delegate{
            var sensor=new Sensor();sensor.mouse.mode=1;
            var d=new Device(sensor.Exchange);var sample=d.OpenDpiReader(d.Read());
            foreach(int v in new[]{0,50,555,25650,65535}){
                sensor.Set(v);Guarded(()=>sample(),"DPI value");
            }
            sensor.Set(1600);sensor.reply[0]=1;Guarded(()=>sample(),"sensor response");
            sensor.reply=new byte[]{0,6,64};Guarded(()=>sample(),"sensor response");
            sensor.reply=null;Guarded(()=>sample(),"sensor response");
            sensor.mouse.Clean();
        });
        Test("DPI reader checks paired mouse identity at open",delegate{
            var sensor=new Sensor();var d=new Device(sensor.Exchange);var snapshot=d.Read();
            Guarded(()=>d.OpenDpiReader(null),"identity");
            var old=snapshot.Copy();old.Firmware="other";
            Guarded(()=>d.OpenDpiReader(old),"identity");
            sensor.mouse.unit++;
            Guarded(()=>d.OpenDpiReader(snapshot),"changed");
            var replacement=new Device(sensor.Exchange);
            Guarded(()=>replacement.OpenDpiReader(snapshot),"identity");
            Expect(sensor.lookups==0 && sensor.samples==0,"wrong mouse was queried for DPI");
            sensor.mouse.Clean();
        });
        Test("DPI monitor rejects missing sensor without making a sample request",delegate{
            var sensor=new Sensor{index=0};var d=new Device(sensor.Exchange);var snapshot=d.Read();
            Guarded(()=>d.OpenDpiReader(snapshot),"features");
            Expect(sensor.lookups==1&&sensor.samples==0,"unexpected sample request");
            sensor.mouse.Clean();
        });
    }
    static void AutoTests(){
        const string unit="54-01-02-03";
        Func<bool> wanted=()=>true;
        Test("selection and DPI skip battery discovery, full reads refresh the charge",delegate{
            var sensor=new Sensor();sensor.mouse.mode=1;
            int lookups=0,charge=91;
            var device=new Device((ix,op,p)=>{
                if(ix==0 && op==0 && p.SequenceEqual(new byte[]{16,0}))lookups++;
                if(ix==6 && op==0)return new byte[]{(byte)charge};
                return sensor.Exchange(ix,op,p);
            });
            var expected=sensor.mouse.Open().Read();
            sensor.Set(1600);
            Expect(device.AutoSelect(unit,1,wanted)==1&&device.OpenDpiReader(expected)()==1600,"read-only operations");
            Expect(lookups==0,"unneeded battery feature request");
            Expect(device.Read().Battery==91&&lookups==1,"first battery read");
            charge=10;
            Expect(device.Read().Battery==10&&lookups==1,"cached stale charge or repeated feature request");
            sensor.mouse.Clean();
        });
        Test("active slot is read-only in both modes and rejects invalid responses",delegate{
            var m=new Mouse();var h=m.Open();
            Expect(h.ReadActiveSlot()==0,"unexpected slot in host mode");
            m.mode=1;m.selected=5;Expect(h.ReadActiveSlot()==5,"wrong active slot");
            m.selected=0;Guarded(()=>h.ReadActiveSlot(),"active profile");
            m.selected=6;Guarded(()=>h.ReadActiveSlot(),"active profile");
            m.mode=3;Guarded(()=>h.ReadActiveSlot(),"mode");
            Expect(m.reads==0,"active slot read touched memory");m.Clean();
        });
        Test("automatic selection is on demand and never reselects an active slot",delegate{
            var m=new Mouse{mode=1};m.Enable(5);var h=m.Open();
            var reads=new HashSet<byte>();
            m.before=(op,p)=>{if(op==0x50)reads.Add(p[1]);};
            Expect(h.AutoSelect(unit,1,wanted)==1,"same target");m.Clean();
            Expect(reads.Count==0 && m.reads==0,"already active slot should not reread stored pages");
            reads.Clear();Expect(h.AutoSelect(unit,5,wanted)==5,"requested slot not selected");
            Expect(reads.SetEquals(new byte[]{0,5}),"read unrelated memory");
            Expect(h.AutoSelect(unit,5,wanted)==5 && m.runtime.SequenceEqual(new[]{"select 5"}),"unnecessary reselection");
            VerifyOrder(m);Expect(Files().Length==0,"automatic switching created files");
        });
        Test("automatic switching refuses host control, foreign identities and unsafe targets",delegate{
            var m=new Mouse();m.Enable(2);var h=m.Open();
            Guarded(()=>h.AutoSelect(unit,2,wanted),"onboard");m.mode=1;
            Guarded(()=>h.AutoSelect(unit,0,wanted),"slot");Guarded(()=>h.AutoSelect(unit,6,wanted),"slot");
            Guarded(()=>h.AutoSelect(unit,2,null),"check");Guarded(()=>h.AutoSelect("wrong",2,wanted),"paired");
            Guarded(()=>h.AutoSelect(unit,3,wanted),"enabled");
            m.version++;Guarded(()=>m.Open().AutoSelect(unit,2,wanted),"firmware");
            Guarded(()=>h.AutoSelect(unit,2,wanted),"firmware");m.version--;
            m.s[0][6]^=1;Guarded(()=>h.AutoSelect(unit,2,wanted),"directory");m.s[0][6]^=1;
            m.s[0][5]=5;Seal(m.s[0]);Guarded(()=>h.AutoSelect(unit,2,wanted),"directory");m.s[0][5]=2;Seal(m.s[0]);
            m.s[2][0]=2;Guarded(()=>h.AutoSelect(unit,2,wanted),"checksum");Seal(m.s[2]);
            Guarded(()=>h.AutoSelect(unit,2,wanted),"1,000");m.s[2][0]=1;
            m.s[2][1]=5;Seal(m.s[2]);Guarded(()=>h.AutoSelect(unit,2,wanted),"DPI");m.s[2][1]=1;
            m.s[2][35]=0;Seal(m.s[2]);Guarded(()=>h.AutoSelect(unit,2,wanted),"click");m.Clean();
        });
        Test("automatic switching validates only referenced sequence pages and offsets",delegate{
            var m=new Mouse{mode=1};m.Enable(2);var h=m.Open();
            foreach(byte[] b in new[]{new byte[]{0,5,0,0},new byte[]{0,16,0,0},new byte[]{0,7,0,255},new byte[]{16,7,0,0}}){
                b.CopyTo(m.s[2],44);Seal(m.s[2]);Guarded(()=>h.AutoSelect(unit,2,wanted),"macro");
            }
            new byte[]{0,7,0,0,0,7,0,10}.CopyTo(m.s[2],44);Seal(m.s[2]);
            Tap(4).CopyTo(m.s[7],0);Guarded(()=>h.AutoSelect(unit,2,wanted),"sequence");m.Clean();
            Tap(5).CopyTo(m.s[7],10);var reads=m.reads;
            Expect(h.AutoSelect(unit,2,wanted)==2 && m.reads-reads<56,"did not share sequence page reads");
            Expect(m.runtime.SequenceEqual(new[]{"select 2"}),"unexpected commands");VerifyOrder(m);
        });
        Test("automatic switch checks the latest focus immediately before selection",delegate{
            var m=new Mouse{mode=1};m.Enable(2);var h=m.Open();
            Expect(h.AutoSelect(unit,2,()=>false)==0 && m.reads==0,"stale request read profiles");
            bool latest=true;
            m.after=(op,p)=>{if(op==0x40 && m.reads>0)latest=false;};
            Expect(h.AutoSelect(unit,2,()=>latest)==0 && !latest,"superseded request selected a slot");m.Clean();
            bool checkedFocus=false;
            m.before=(op,p)=>{if(op==0x30)Expect(checkedFocus,"missing final callback");checkedFocus=false;};
            m.after=(op,p)=>{if(op==0x30)latest=false;};
            latest=true;
            Expect(h.AutoSelect(unit,2,()=>{checkedFocus=true;return latest;})==0,"superseded completion was published");
            m.before=null;m.after=null;
            Expect(h.AutoSelect(unit,1,wanted)==1 && m.runtime.SequenceEqual(new[]{"select 2","select 1"}),"latest focus lost");VerifyOrder(m);
        });
        Test("automatic switch aborts mid-read identity, mode and directory changes",delegate{
            var m=new Mouse{mode=1};m.Enable(2);var h=m.Open();
            Action<Action> change=action=>{m.after=(op,p)=>{if(op==0x50 && p[1]==2 && p[3]==0)action();};};
            change(()=>m.unit++);Guarded(()=>h.AutoSelect(unit,2,wanted),"changed");m.unit--;
            change(()=>m.mode=2);Guarded(()=>h.AutoSelect(unit,2,wanted),"changed");m.mode=1;
            int queries=0;
            m.after=(op,p)=>{if(op==0x40 && ++queries==2)m.mode=2;};
            Guarded(()=>h.AutoSelect(unit,2,wanted),"onboard");m.mode=1;
            queries=0;m.after=(op,p)=>{if(op==0x40 && ++queries==2)m.unit++;};
            Guarded(()=>h.AutoSelect(unit,2,wanted),"changed");m.unit--;
            change(()=>{m.s[0][6]=0;Seal(m.s[0]);});Guarded(()=>h.AutoSelect(unit,2,wanted),"changed");m.Clean();
        });
        Test("automatic switch verifies actual slot and report rate without retrying the command",delegate{
            var m=new Mouse{mode=1,ignoreSelect=true};m.Enable(2);var h=m.Open();
            Guarded(()=>h.AutoSelect(unit,2,wanted),"verified");m.ignoreSelect=false;
            var slow=new Device((ix,op,p)=>{var r=m.Reply(ix,op,p);if(ix==7)r[0]=2;return r;});
            Guarded(()=>slow.AutoSelect(unit,2,wanted),"1,000");
            Guarded(()=>slow.AutoSelect(unit,2,wanted),"1,000");
            Expect(m.runtime.SequenceEqual(new[]{"select 2","select 2"}),"selection command retried");VerifyOrder(m);
        });
    }
    static void ProfileBackupTests(){
        // Keep source files separate so VerifyBefore counts just the automatic backup.
        int[] all={1,2,3,4,5};
        Func<ImageData,int[],string> export=(image,slots)=>{
            string dir=Path.Combine(folder,"source");
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,Guid.NewGuid().ToString("N")+".g604");
            ProfileBackup.SaveAs(image,slots,path,false);
            return path;
        };
        Test("Save As respects the chosen filename, overwrite consent and failed replacement",delegate{
            var m=new Mouse();Name(m.s[3],"Spare");var x=m.Open().Read();
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"My profiles \u2013 \u65e5\u672c.g604");
            int[] pick={3};
            ProfileBackup.SaveAs(x,all,path,false);
            Expect(ImageData.Load(path).Same(x),"named full backup changed");
            var original=File.ReadAllBytes(path);
            Fails<IOException>(()=>ProfileBackup.SaveAs(x,pick,path,false),"");
            Expect(File.ReadAllBytes(path).SequenceEqual(original),"overwrote without consent");
            Guarded(()=>ProfileBackup.SaveAs(x,new int[0],path,true),"");
            using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
                Fails<IOException>(()=>ProfileBackup.SaveAs(x,pick,path,true),"");
            Expect(File.ReadAllBytes(path).SequenceEqual(original),"failed replacement damaged original");
            ProfileBackup.SaveAs(x,pick,path,true);
            var saved=ProfileBackup.Load(path);
            Expect(saved.Slots.SequenceEqual(pick)&&saved.Image.Label(3)=="Spare","partial replacement did not verify");
            ProfileBackup.SaveAs(x,all,path,true);
            Expect(ImageData.Load(path).Same(x),"full replacement did not verify");
            Expect(Directory.GetFileSystemEntries(folder).Single()==path,"unexpected temporary file");m.Clean();
        });
        Test("all 31 backup selections and 211 valid restore selections preserve the other slots",delegate{
            var m=new Mouse{mode=1};var x=m.Open().Read();var src=x.Copy();
            foreach(int n in all){
                Name(src.S[n],"Saved "+n);
                src.S[0][4*n-2]=(byte)(n%2);
            }
            Seal(src.S[0]);
            Func<int,int[]> selected=bits=>all.Where(n=>(bits&(1<<(n-1)))!=0).ToArray();
            int count=0;
            for(int mask=1;mask<=31;mask++){
                var slots=selected(mask);
                var saved=ProfileBackup.Load(export(src,slots.Reverse().ToArray()));
                Expect(saved.Slots.SequenceEqual(slots),"wrong slot numbers in file");
                for(int sub=mask;sub!=0;sub=(sub-1)&mask){
                    var pick=selected(sub);
                    var restored=RestorePlan.Create(x,saved,pick);
                    foreach(int n in all){
                        var wanted=pick.Contains(n)?src:x;
                        Expect(wanted.S[n].SequenceEqual(restored.S[n])&&wanted.Enabled(n)==restored.Enabled(n),
                            "incorrect slot "+n+" in "+mask+"/"+sub);
                    }
                    count++;
                }
            }
            Expect(count==211,"incomplete selection coverage");m.Clean();
        });
        Test("opaque macros require a full backup and matching storage",delegate{
            var m=new Mouse();new byte[]{0,7,0,0}.CopyTo(m.s[2],48);Seal(m.s[2]);
            m.s[7][0]=0x80;
            var x=m.Open().Read();
            Guarded(()=>export(x,new[]{2}),"all five");
            var backup=ProfileBackup.Load(export(x,all));
            Expect(RestorePlan.Create(x,backup,new[]{2}).Same(x),"could not preserve original macro");
            var other=x.Copy();other.S[7][0]=0xff;
            Guarded(()=>RestorePlan.Create(other,backup,new[]{2}),"macro");
            other=x.Copy();other.Unit="other";
            Guarded(()=>RestorePlan.Create(other,backup,new[]{1}),"G604");
            m.Clean();
        });
        Test("disabled-only backup excludes unselected names and unrelated macro bytes",delegate{
            var m=new Mouse();Name(m.s[1],"Private profile");Name(m.s[3],"Archived");
            Tap(5).CopyTo(m.s[7],0);Tap(26).CopyTo(m.s[7],10);Tap(27).CopyTo(m.s[12],0);
            new byte[]{0,7,0,0}.CopyTo(m.s[3],48);Seal(m.s[3]);
            new byte[]{0,7,0,10}.CopyTo(m.s[1],48);Seal(m.s[1]);
            var x=m.Open().Read();string path=export(x,new[]{3});
            var saved=ProfileBackup.Load(path);var bytes=File.ReadAllBytes(path);
            Expect(saved.Slots.SequenceEqual(new[]{3})&&!saved.Image.Enabled(3)&&saved.Image.Label(3)=="Archived","wrong disabled slot");
            Expect(saved.Image.Sequence(ImageData.Button(saved.Image.S[3],4)).SequenceEqual(Tap(5)),"missing selected sequence");
            foreach(var secret in new[]{Encoding.Unicode.GetBytes("Private profile"),Tap(26),Tap(27)})
                Expect(!BitConverter.ToString(bytes).Contains(BitConverter.ToString(secret)),"unselected data in export");
            bytes[bytes.Length/2]^=1;File.WriteAllBytes(path+".bad",bytes);
            Guarded(()=>ProfileBackup.Load(path+".bad"),"");m.Clean();
        });
        Test("all-slot export is legacy compatible and can restore one or all five slots",delegate{
            var m=new Mouse{mode=1};var h=m.Open();var x=h.Read();var source=x.Copy();
            foreach(int n in all)Name(source.S[n],"Saved "+n);
            source.S[0][14]=1;Seal(source.S[0]);
            string path=export(source,all);
            Expect(ImageData.Load(path).Same(source),"full export lost legacy compatibility");
            var backup=ProfileBackup.Load(path);
            Expect(backup.Slots.SequenceEqual(all),"missing slots in full backup");
            var single=RestorePlan.Create(x,backup,new[]{4});
            Expect(single.Enabled(4)&&single.Label(4)=="Saved 4"&&all.Where(n=>n!=4).All(n=>single.S[n].SequenceEqual(x.S[n])),
                   "single-slot selection changed another profile");
            var plan=RestorePlan.Create(x,backup,all);
            Expect(h.Save(x,plan,all,folder).Same(source),"full restore mismatch");
            VerifyOrder(m,1,2,3,4,5,0);VerifyBefore(x);
            Expect(m.runtime.Count==0,"renaming active slot reset DPI");
            var previous=ProfileBackup.Load(Files().Single());
            Expect(RestorePlan.Create(source,previous,all).Same(x),"cannot recover from automatic backup");
        });
        Test("batch restore shares a long sequence, protects unchecked slots and skips a repeated save",delegate{
            var original=new Mouse().Open().Read();var d=new Draft(original,2){Enabled=true};
            var code=LongSequence(4);d.Extra[4]=code;Name(d.P,"Work");
            var src=d.Plan(original);ImageData.Button(src.S[2],4).CopyTo(src.S[5],32+20*4);Name(src.S[5],"Spare");
            int[] slots={2,5};var backup=ProfileBackup.Load(export(src,slots));
            var m=new Mouse{mode=1};m.Enable(5);Tap(22).CopyTo(m.s[7],0);
            new byte[]{0,7,0,0}.CopyTo(m.s[1],48);Seal(m.s[1]);
            for(int p=10;p<16;p++)m.s[p][0]=0xa5; // Only pages 8 and 9 can be staged.
            var h=m.Open();var x=h.Read();var plan=RestorePlan.Create(x,backup,slots);
            var y=h.Save(x,plan,slots,folder);var a=ImageData.Button(y.S[2],4);var b=ImageData.Button(y.S[5],20);
            Expect(y.Enabled(2)&&!y.Enabled(5)&&y.Label(2)=="Work"&&y.Label(5)=="Spare","names or enabled flags lost");
            Expect(a.SequenceEqual(b)&&y.Sequence(a).SequenceEqual(code),"shared macro lost across layers");
            Expect(new[]{1,3,4,6,7,10,11,12,13,14,15}.All(p=>y.S[p].SequenceEqual(x.S[p])),"unselected sector changed");
            Expect(h.Save(y,RestorePlan.Create(y,backup,slots),slots,folder).Same(y),"repeated restore changed data");
            Expect(m.runtime.Count==0,"unrelated slot reselected");VerifyOrder(m,8,9,2,5,0);VerifyBefore(x);
        });
        Test("invalid selections, missing profiles and disabling the active profile fail before writing",delegate{
            var m=new Mouse{mode=1};var h=m.Open();var x=h.Read();
            var source=new Mouse();source.Enable(2);source.s[0][2]=0;Seal(source.s[0]);
            var partial=ProfileBackup.Load(export(source.Open().Read(),new[]{1,2}));
            foreach(var invalid in new[]{new int[0],new[]{2,2},new[]{0},new[]{6}}){
                Guarded(()=>export(x,invalid),"");
                Guarded(()=>RestorePlan.Create(x,partial,invalid),"");
                Guarded(()=>h.Save(x,x,invalid,folder),"");
            }
            Guarded(()=>RestorePlan.Create(x,partial,new[]{2,3}),"");
            Guarded(()=>RestorePlan.Create(x,partial,new[]{1,2}),"");
            var plan=Edit(x,2,false).Plan(x);
            Name(plan.S[4],"Unexpected");Guarded(()=>h.Save(x,plan,new[]{2,3},folder),"");
            plan.S[4]=x.S[4].ToArray();Name(m.s[5],"Newer");
            Guarded(()=>h.Save(x,plan,new[]{2,3},folder),"");
            m.Clean();Expect(Files().Length==0,"failed preflight created a backup");
        });
        Test("interrupted batch preserves one recovery image and leaves the directory untouched",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            var first=Edit(x,2,false).Plan(x);var plan=Edit(first,4,false).Plan(first);
            m.before=(op,p)=>{if(op==0x70&&m.sector==4)throw new TimeoutException("profile interrupted");};
            var failure=Fails<IOException>(()=>h.Save(x,plan,new[]{2,4},folder),"");
            VerifyBefore(x);
            Expect(failure.Message.Contains(Files()[0])&&m.started.SequenceEqual(new[]{2,4})&&m.committed.SequenceEqual(new[]{2}),
                   "missing recovery path or retried profile");
            Expect(m.s[0].SequenceEqual(x.S[0])&&m.s[4].SequenceEqual(x.S[4]),"partial batch enabled unfinished profile");
        });
    }
    static void Workflows(){
        MonitorTests();
        AutoTests();
        ProfileBackupTests();
        Test("slot zero is never a valid switch target",delegate{
            var m=new Mouse();var d=m.Open();var initial=d.Read();
            Guarded(()=>d.Switch(initial,0),"profile");m.Clean();
            m.mode=1;var active=d.Read();
            Guarded(()=>d.Switch(active,0),"profile");m.Clean();
        });
        Test("slot activation reuses onboard mode across restarts with no settings files",delegate{
            var m=new Mouse();m.Enable(5);var d=m.Open();
            var x=d.Switch(d.Read(),1);
            var reopened=m.Open();
            Expect(x.Current==1 && x.Same(reopened.Read()),"slot status after restart");
            var y=reopened.Switch(x,5);
            Expect(y.Mode==1 && y.Current==5 && y.Rate==1000,"slot five");
            Expect(!Directory.Exists(folder) && m.runtime.SequenceEqual(new[]{"mode 1","select 1","select 5"}),"unexpected settings or mode writes");
            VerifyOrder(m);
        });
        Test("16-sector fixture read and independent checksum vector",delegate{
            var m=new Mouse();var a=m.Open().Read();
            Expect(a.Mode==2&&a.Current==0&&a.Unit=="54-01-02-03"&&a.Firmware=="21.1.14"&&a.Rate==1000,"identity/state");
            Expect(a.S.SelectMany(x=>x).SequenceEqual(fixture)&&m.reads==256,"read bytes");
            Expect(a.Enabled(1)&&!a.Enabled(2)&&a.FreePage()==7,"slot list");
            var v=Encoding.ASCII.GetBytes("123456789");Expect(Crc(v,9)==0x29b1&&ImageData.Crc(v,9)==0x29b1,"CRC vector");
            m.Clean();
        });
        Test("identical save is read-only and creates no backup",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            var y=h.Save(x,new Draft(x,1).Plan(x),1,folder);Expect(x.Same(y)&&Files().Length==0,"not a no-op");m.Clean();
        });
        Test("preserve standalone modifier usages and modifier flags on both layers",delegate{
            var m=new Mouse{mode=1};var p=m.s[1];
            // G5 and G8 both hold Left Shift in issue #1. Also cover the flags-only form.
            byte[] usages={0xE0,0xE1,0xE2,0xE3,0xE1,0xE4,0xE5,0xE6,0xE7};
            foreach(int layer in new[]{0,16}){
                for(int i=0;i<usages.Length;i++)new byte[]{128,2,0,usages[i]}.CopyTo(p,32+4*(layer+3+i));
                new byte[]{128,2,2,0}.CopyTo(p,32+4*(layer+12));
            }
            Seal(p);var h=m.Open();var x=h.Read();var d=new Draft(x,1);
            var bindings=ImageData.Slice(p,32,128);
            d.Set(4,new byte[]{128,2,0,0xE1});d.Set(16+7,new byte[]{128,2,0,0xE1});
            Expect(h.Save(x,d.Plan(x),1,folder).Same(x),"unchanged modifier bindings caused a save");m.Clean();
            Name(d.P,"Modifiers");h.Save(x,d.Plan(x),1,folder);
            var y=m.Open().Read();
            Expect(y.Label(1)=="Modifiers"&&ImageData.Slice(y.S[1],32,128).SequenceEqual(bindings),
                   "renaming changed modifier bytes");
            var copy=new Draft(y,2);copy.Import(y,y,1);
            Expect(copy.Plan(y).S[2].SequenceEqual(y.S[1]),"copy changed modifier bytes");
            VerifyOrder(m,1);VerifyBefore(x);
        });
        Test("rename active slot without resetting its live DPI step",delegate{
            var m=new Mouse{mode=1};var h=m.Open();var x=h.Read();var d=new Draft(x,1);
            const string label="abcdefghijklmnopqrstuvwx";
            Name(d.P,label);var y=h.Save(x,d.Plan(x),1,folder);
            Expect(y.Label(1)==label && m.runtime.Count==0,"renaming reselected the slot");VerifyOrder(m,1);VerifyBefore(x);
            d=new Draft(y,1);d.P[1]=2;y=h.Save(y,d.Plan(y),1,folder);
            d=new Draft(y,1);d.Set(5,new byte[]{128,2,1,43});h.Save(y,d.Plan(y),1,folder);
            Expect(m.runtime.SequenceEqual(new[]{"select 1","select 1"}),"actual DPI or binding change not applied");VerifyOrder(m,1,1,1);
        });
        Test("variable holds and gaps survive copy and a timing-only edit",delegate{
            // A, B, C with holds of 255, 0 and 1000 ms and gaps of 511 and 767 ms.
            // An 0xff in a delay operand must not terminate the sequence.
            byte[] code={0x43,0,4,0x40,0,255,0x44,0,4,0x40,1,255,
                         0x43,0,5,0x44,0,5,0x40,2,255,
                         0x43,0,6,0x40,3,232,0x44,0,6,0xff};
            var m=new Mouse();var h=m.Open();var x=h.Read();
            var d=new Draft(x,1);d.Extra[4]=code;
            var saved=h.Save(x,d.Plan(x),1,folder);
            var copy=new Draft(saved,2);copy.Import(saved,saved,1);
            var y=h.Save(saved,copy.Plan(saved),2,folder);
            Expect(y.Sequence(ImageData.Button(y.S[2],4)).SequenceEqual(code),"copy lost variable timing");
            var changed=code.ToArray();changed[11]=0; // First gap is now 256 ms.
            var edit=new Draft(y,2);edit.Extra[4]=changed;
            h.Save(y,edit.Plan(y),2,folder);
            var z=m.Open().Read();
            Expect(z.Sequence(ImageData.Button(z.S[2],4)).SequenceEqual(changed),"gap edit lost on reread");
            Expect(z.S[1].SequenceEqual(y.S[1])&&z.S[7].SequenceEqual(y.S[7])&&
                   z.Sequence(ImageData.Button(z.S[1],4)).SequenceEqual(code),"original sequence changed");
            VerifyOrder(m,7,1,2,8,2);
        });
        Test("one-shot chords, press/release and repeat while held survive save and copy",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=new Draft(x,1);
            // Ctrl+Shift+T releases T, Shift, Ctrl. Single-byte markers separate phases or end a repeat.
            d.Extra[4]=new byte[]{0x43,1,0xe0,0x43,2,0xe1,0x43,0,0x17,0x40,0,50,
                                  0x44,0,0x17,0x44,2,0xe1,0x44,1,0xe0,0xff};
            d.Extra[5]=new byte[]{0x43,0,4,0x44,0,4,1,0x43,0,5,0x44,0,5,0xff};
            d.Extra[20]=new byte[]{0x43,0,6,0x44,0,6,0x40,0,75,2,0xff};
            var y=h.Save(x,d.Plan(x),1,folder);
            var copy=new Draft(y,2);copy.Import(y,y,1);h.Save(y,copy.Plan(y),2,folder);
            var z=m.Open().Read();
            foreach(int slot in new[]{1,2})foreach(var item in d.Extra){
                var code=z.Sequence(ImageData.Button(z.S[slot],item.Key));
                Expect(code!=null&&code.SequenceEqual(item.Value),"macro changed in slot "+slot+", input "+item.Key);
            }
            VerifyOrder(m,7,1,2);
        });
        Test("recorded keys distinguish case, modifiers and numeric keypad",delegate{
            for(int i=0;i<26;i++)
                Expect(Sequences.CapturedName(Key.A+i,0)==((char)('a'+i)).ToString(),"plain letter "+(Key.A+i));
            Expect(Sequences.CapturedName(Key.A,1)=="Ctrl+A","Ctrl+A");
            Expect(Sequences.CapturedName(Key.A,2)=="Shift+A","Shift+A");
            Expect(Sequences.CapturedName(Key.T,3)=="Ctrl+Shift+T","Ctrl+Shift+T");
            Expect(Sequences.CapturedName(Key.None,16)=="Right Ctrl","right Ctrl tap");
            Expect(Sequences.CapturedName(Key.E,64)=="Right Alt+E","right Alt");
            Expect(Sequences.CapturedName(Key.OemComma,2)=="Shift+Comma","literal comma");
            Expect(Sequences.CapturedName(Key.D0,0)=="0"&&Sequences.CapturedName(Key.NumPad0,0)=="Num0","keypad");
            Expect(Sequences.CapturedName(Key.PageUp,0)=="PgUp"&&Sequences.CapturedName(Key.PageDown,0)=="PgDn"&&
                   Sequences.CapturedName(Key.F24,0)=="F24"&&Sequences.CapturedName(Key.Return,0)=="Enter","named keys");
            Expect(Sequences.CapturedName(Key.VolumeUp,0)==null,"unsupported key silently mapped");
            for(int i=0;i<=255;i++){
                var code=new byte[]{0x43,(byte)i,4,0x44,(byte)i,4,0xff};
                Expect(Sequences.Describe(code)==Sequences.CapturedName(Key.A,(byte)i),"modifier flags "+i);
            }
        });
        Test("compact modifier masks and standalone Ctrl survive save, copy and reopen",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=new Draft(x,1);
            // Modifier flags are part of the same key-down and key-up instructions.
            d.Extra[4]=new byte[]{0x43,3,0x17,0x40,0,50,0x44,3,0x17,0xff};
            d.Extra[5]=new byte[]{0x43,1,0,0x40,0,75,0x44,1,0,0xff};
            d.Extra[20]=new byte[]{0x43,0x20,4,0x44,0x20,4,0xff};
            d.Extra[21]=new byte[]{0x43,1,6,0x44,1,6,0x40,0,25,0x43,1,0x19,0x44,1,0x19,0xff};
            d.Extra[6]=new byte[]{0x43,2,4,0x44,2,4,0x40,0,25,0x43,0,5,0x44,0,5,0xff};
            Expect(Sequences.Describe(d.Extra[4])=="Ctrl+Shift+T","lost combined modifier flags");
            Expect(Sequences.Describe(d.Extra[5])=="Ctrl","lost standalone Ctrl");
            Expect(Sequences.Describe(d.Extra[20])=="Right Shift+A","lost right modifier");
            var saved=h.Save(x,d.Plan(x),1,folder);
            var copy=new Draft(saved,2);copy.Import(saved,saved,1);
            h.Save(saved,copy.Plan(saved),2,folder);
            var after=m.Open().Read();
            foreach(int slot in new[]{1,2})foreach(var item in d.Extra){
                var b=ImageData.Button(after.S[slot],item.Key);
                var code=after.Sequence(b);
                Expect(code!=null&&code.SequenceEqual(item.Value),"compact binding changed on read");
                if(item.Key==6)Expect(Sequences.Describe(code)=="Shift+A \u2192 b","saved sequence letter case");
                Expect(ImageData.Slice(after.S[b[1]],ImageData.Word(b,2),item.Value.Length).SequenceEqual(item.Value),
                       "compact bytes changed in slot "+slot+", input "+item.Key);
            }
            VerifyOrder(m,7,1,2);
        });
        Test("refuse malformed chords, invalid phase boundaries and unsafe repeat modes",delegate{
            var m=new Mouse();var x=m.Open().Read();var d=new Draft(x,1);
            foreach(byte[] code in new[]{
                new byte[]{0x43,1,6,0x44,0,6,0xff}, // Ctrl missing on key up
                new byte[]{0x43,2,4,0x44,2,0,0xff}, // key missing on release
                new byte[]{0x43,1,0,0x44,2,0,0xff}, // changed standalone modifier
                new byte[]{0x43,0,0,0x44,0,0,0xff}, // neither modifier nor key
                new byte[]{0x43,1,1,0x44,1,1,0xff}, // HID error usage
                new byte[]{0x43,2,0xff,0x44,2,0xff,0xff}, // invalid keyboard usage
                new byte[]{0x43,1,0xe1,0x44,1,0xe1,0xff}, // wrong flag for Shift
                new byte[]{0x43,1,0xe0,0x43,0,4,0x44,0,4,0xff}, // Ctrl left down
                new byte[]{0x43,1,0xe0,0x43,2,0xe1,0x43,0,4,0x44,0,4,0x44,1,0xe0,0x44,2,0xe1,0xff},
                new byte[]{0x43,1,0xe0,1,0x44,1,0xe0,0xff}, // modifier spans release
                new byte[]{0x43,0,4,0x44,0,4,1,0xff}, // missing release action
                new byte[]{0x43,0,4,0x44,0,4,1,0x43,0,5,0x40,0,10,0x44,0,5,2,0xff},
                new byte[]{0x43,0,4,0x40,0,50,0x44,0,4,3,0xff}, // infinite repeat
                new byte[]{0x43,0,4,0x44,0,4,2,0xff},
                new byte[]{0x43,0,4,0x40,0,0,0x44,0,4,0x40,0,0,2,0xff}
            }){
                Expect(!Sequences.Valid(code),"unsafe sequence "+BitConverter.ToString(code));
                d.Extra[4]=code;Guarded(()=>d.Plan(x),"sequence");
            }
            m.Clean();
        });
        Test("long sequences share noncontiguous pages without overwriting occupied storage",delegate{
            var m=new Mouse();m.Enable(2);
            for(int p=8;p<16;p++)if(p!=9)m.s[p][0]=0xa5;
            var h=m.Open();var x=h.Read();var d=new Draft(x,2);
            var code=LongSequence(4);d.Extra[4]=code;d.Extra[20]=code.ToArray();
            var shortBank=x.Copy();shortBank.S[9][0]=0xa5;
            Guarded(()=>d.Plan(shortBank),"sequence");m.Clean();
            h.Save(x,d.Plan(x),2,folder);VerifyBefore(x);
            var y=m.Open().Read();var b=ImageData.Button(y.S[2],4);
            Expect(m.committed.Take(2).OrderBy(p=>p).SequenceEqual(new[]{7,9})&&
                   m.committed.Skip(2).SequenceEqual(new[]{2}),"expected both pages before the profile");
            Expect(b.SequenceEqual(ImageData.Button(y.S[2],20))&&y.Sequence(b).SequenceEqual(code),"lost data or duplicate storage");
            Expect(Enumerable.Range(6,10).Where(p=>p!=7&&p!=9).All(p=>x.S[p].SequenceEqual(y.S[p])),"occupied storage changed");
            var other=new Draft(y,3);other.Extra[5]=Tap(8);
            Guarded(()=>other.Plan(y),"sequence");
        });
        Test("storage sets the tap count and freed continuation pages can be reused",delegate{
            foreach(bool timed in new[]{true,false}){
                var m=new Mouse();var x=m.Open().Read();var d=new Draft(x,1);
                int count=timed?185:370;
                Func<int,byte[]> sequence=n=>{
                    var data=new List<byte>();
                    for(int i=0;i<n;i++){
                        if(timed&&i>0)data.AddRange(new byte[]{64,0,50});
                        if(timed)data.AddRange(Tap(4).Take(9));
                        else data.AddRange(new byte[]{67,0,4,68,0,4});
                    }
                    data.Add(255);return data.ToArray();
                };
                d.Extra[4]=sequence(count);
                var y=d.Plan(x);
                Expect(y.Sequence(ImageData.Button(y.S[1],4)).SequenceEqual(d.Extra[4]),"full bank readback");
                Expect(y.FreePages().Length==0,"referenced pages must stay reserved");
                var damaged=y.Copy();damaged.S[8][2]^=1;
                Expect(damaged.Sequence(ImageData.Button(y.S[1],4))==null,"bad continuation checksum");
                d.Extra[4]=sequence(count+1);Guarded(()=>d.Plan(x),"sequence");
                var remove=new Draft(y,1);
                remove.Set(4,ImageData.Button(x.S[1],4));
                Expect(remove.Plan(y).FreePages().Length==9,"could not recycle released pages");
                m.Clean();
            }
        });
        Test("switching checks continuation data and rejects invalid jumps and cycles",delegate{
            var m=new Mouse{mode=1};m.Enable(2);
            new byte[]{0,7,0,0}.CopyTo(m.s[2],44);Seal(m.s[2]);
            var code=LongSequence(4);
            Array.Copy(code,m.s[7],246);new byte[]{0x60,0,9,0,0}.CopyTo(m.s[7],246);
            Array.Copy(code,246,m.s[9],0,code.Length-246);
            var h=m.Open();var x=h.Read();
            Expect(x.Sequence(ImageData.Button(x.S[2],3)).SequenceEqual(code),"failed to follow continuation");
            m.s[9][2]^=1;Guarded(()=>h.Switch(x,2),"changed");m.s[9][2]^=1;
            foreach(byte page in new byte[]{5,16,7}){
                m.s[7][248]=page;
                Expect(h.Read().Sequence(ImageData.Button(x.S[2],3))==null,"accepted invalid continuation");
                Guarded(()=>h.AutoSelect(x.Unit,2,()=>true),"sequence");m.Clean();
            }
            m.s[7][248]=9;
            bool wanted=true;m.after=(op,p)=>{if(op==0x50&&p[1]==9)wanted=false;};
            Expect(h.AutoSelect(x.Unit,2,()=>wanted)==0&&!wanted,"selected after cancellation on continuation");
            m.Clean();m.after=null;
            Expect(h.AutoSelect(x.Unit,2,()=>true)==2,"valid continuation blocked");
            VerifyOrder(m);
        });
        Test("identical sequence edits allocate nothing even without free pages",delegate{
            var m=new Mouse{mode=1};var h=m.Open();
            Tap(4).CopyTo(m.s[7],0);Tap(5).CopyTo(m.s[7],10);
            new byte[]{0,7,0,0,0,7,0,10}.CopyTo(m.s[1],44);Seal(m.s[1]);
            for(int i=8;i<16;i++)m.s[i][0]=0xa5;
            var x=h.Read();Guarded(()=>x.FreePage(),"free sequence");
            var d=new Draft(x,1);d.Extra[3]=Tap(4);d.Extra[4]=Tap(5);
            for(int i=0;i<2;i++)Expect(h.Save(x,d.Plan(x),1,folder).Same(x),"identical edit changed the snapshot");
            Expect(Files().Length==0,"unexpected backup");m.Clean();
            d.Extra[4]=Tap(6);Guarded(()=>d.Plan(x),"free sequence");
            m.s[8][0]=255;x=h.Read();var y=h.Save(x,d.Plan(x),1,folder);
            Expect(y.Sequence(ImageData.Button(y.S[1],3)).SequenceEqual(Tap(4)) &&
                   y.Sequence(ImageData.Button(y.S[1],4)).SequenceEqual(Tap(6)),"mixed sequence edits lost");
            VerifyOrder(m,8,1);VerifyBefore(x);
        });
        Test("unsupported imports require matching dependency storage and valid pointers",delegate{
            var m=new Mouse();m.s[6][0]=0x60;var x=m.Open().Read();var src=x.Copy();
            new byte[]{0,6,0,0}.CopyTo(src.S[1],44);Seal(src.S[1]);
            var d=new Draft(x,2);src.S[8][0]^=1;
            Guarded(()=>d.Import(x,src,1),"macro");Expect(d.P.SequenceEqual(x.S[2]),"failed import changed draft");
            src.S[8][0]^=1;d.Import(x,src,1);Expect(d.Plan(x).S[2].SequenceEqual(src.S[1]),"safe import changed macro");
            src.S[1][47]=255;Seal(src.S[1]);Guarded(()=>d.Import(x,src,1),"macro");m.Clean();
        });
        Test("enable-only save writes directory only",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var p=new Draft(x,5){Enabled=true}.Plan(x);
            var y=h.Save(x,p,5,folder);Expect(y.Enabled(5)&&y.Same(p),"activation");VerifyOrder(m,0);VerifyBefore(x);
        });
        Test("compound slot save, two layers, deduplicated sequences, copy, export, restore",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            var d=Edit(x,2,true);var p=d.Plan(x);
            Expect(x.S.SelectMany(s=>s).SequenceEqual(fixture),"mutated source");
            var y=h.Save(x,p,2,folder);VerifyBefore(x);VerifyOrder(m,7,2,0);
            Expect(y.Same(p)&&y.Enabled(2)&&y.Label(2)=="Work 2"&&ImageData.Dpis(y.S[2])[1]==900,"profile changes missing");
            Expect(ImageData.Button(y.S[2],5).SequenceEqual(new byte[]{128,2,1,43}),"direct shortcut");
            var b=ImageData.Button(y.S[2],7);
            Expect(b.SequenceEqual(ImageData.Button(y.S[2],23))&&b.SequenceEqual(new byte[]{0,7,0,0}),"deduplication");
            Expect(y.Sequence(b).SequenceEqual(Tap(4))&&y.Sequence(ImageData.Button(y.S[2],8)).SequenceEqual(Tap(5)),"wrong sequences");
            Expect(m.runtime.Count==0&&m.s[6].SequenceEqual(x.S[6]),"active mode or macro bank changed");
            var before=ImageData.Load(Files()[0]);
            var own=ImageData.Load(y.Backup(folder,"after"));Expect(own.Same(y),"backup round trip");
            var clone=new Draft(y,3){Enabled=true};clone.Import(y,own,2);
            var z=h.Save(y,clone.Plan(y),3,folder);Expect(z.S[3].SequenceEqual(y.S[2]),"slot clone");
            var restore=new Draft(z,2){Enabled=before.Enabled(2)};restore.Import(z,before,2);
            var restored=h.Save(z,restore.Plan(z),2,folder);
            Expect(restored.S[2].SequenceEqual(x.S[2])&&!restored.Enabled(2)&&restored.S[3].SequenceEqual(z.S[3]),"slot restore");
            VerifyOrder(m,7,2,0,3,0,2,0);
        });
        Test("restoring a pointer protects an otherwise unreferenced page",delegate{
            var m=new Mouse();Tap(4).CopyTo(m.s[7],0);
            for(int p=8;p<16;p++)m.s[p][0]=0xa5;
            var x=m.Open().Read();var backup=x.Copy();
            new byte[]{0,7,0,0}.CopyTo(backup.S[1],44);Seal(backup.S[1]);
            var d=new Draft(x,2);d.Import(x,backup,1);d.Extra[4]=Tap(6);
            Guarded(()=>d.Plan(x),"sequence");
            x.S[9][0]=255;
            var y=d.Plan(x);
            Expect(x.S[7].SequenceEqual(y.S[7])&&y.Sequence(ImageData.Button(y.S[2],3)).SequenceEqual(Tap(4)),
                   "changed restored data");
            m.Clean();
        });
        Test("import relocates a sequence when prior page is occupied",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var old=Edit(x,3,true).Plan(x);
            Tap(6).CopyTo(m.s[7],0);var now=h.Read();var d=new Draft(now,3){Enabled=true};d.Import(now,old,3);
            var y=h.Save(now,d.Plan(now),3,folder);
            Expect(y.Sequence(ImageData.Button(y.S[3],7)).SequenceEqual(Tap(4))&&now.S[7].SequenceEqual(y.S[7]),"lost sequence or bank");
            VerifyOrder(m,8,3,0);
        });
        Test("preserve foreign pointers and known G HUB sequence bank on edit",delegate{
            var m=new Mouse();var p=m.s[1];Tap(60).CopyTo(m.s[6],0);new byte[]{0,6,0,0,0,6,0,42}.CopyTo(p,32+6*4);Seal(p);
            var h=m.Open();var x=h.Read();var d=new Draft(x,1);d.Extra[8]=Tap(5);var y=h.Save(x,d.Plan(x),1,folder);
            Expect(y.S[6].SequenceEqual(x.S[6])&&ImageData.Button(y.S[1],7).SequenceEqual(ImageData.Button(x.S[1],7)),"foreign sequence mutated");
            Expect(y.Sequence(ImageData.Button(y.S[1],6)).SequenceEqual(Tap(60)),"known sequence lost");VerifyOrder(m,7,1);
        });
        Test("activate alternate slot, reselect it and return to previous slot",delegate{
            var m=new Mouse();m.Enable(4);var h=m.Open();var x=h.Read();
            var y=h.Switch(x,4);Expect(y.Mode==1&&y.Current==4&&y.Same(h.Read()),"onboard activation");
            y=h.Switch(y,4);y=h.Switch(y,1);
            Expect(y.Mode==1&&y.Current==1&&y.Same(h.Read())&&m.runtime.SequenceEqual(new[]{"mode 1","select 4","select 1"}),"wrong mode commands");VerifyOrder(m);
        });
        Test("editing active slot preserves mode and reloads it",delegate{
            var m=new Mouse{mode=1};var h=m.Open();var x=h.Read();var y=h.Save(x,Edit(x,1,false).Plan(x),1,folder);
            Expect(y.Mode==1&&y.Current==1&&m.runtime.SequenceEqual(new[]{"select 1"}),"active slot not reselected");VerifyOrder(m,1);VerifyBefore(x);
        });
    }
    static void Guards(){
        Test("bad model, unsupported format, overlap, invalid mode and CRC",delegate{
            Guarded(()=>new Mouse{model=0x84}.Open(),"G604");
            Guarded(()=>new Mouse{format=4}.Open(),"memory format");
            Guarded(()=>new Mouse{overlap=true}.Open().Read(),"Inconsistent");
            Guarded(()=>new Mouse{mode=3}.Open().Read(),"active profile");
            var m=new Mouse();m.s[2][143]^=1;Guarded(()=>m.Open().Read(),"checksum");
            m=new Mouse();m.s[0][4]^=1;Guarded(()=>m.Open().Read(),"directory");
            m=new Mouse();m.s[0][6]=2;Seal(m.s[0]);Guarded(()=>m.Open().Read(),"directory");m.Clean();
        });
        Test("firmware mismatch read-only, identity change and foreign restore",delegate{
            var m=new Mouse{version=0x15};var h=m.Open();var x=h.Read();Guarded(()=>h.Switch(x,1),"firmware");
            Guarded(()=>h.Save(x,Edit(x,2,false).Plan(x),2,folder),"firmware");
            m.version=0x14;h=m.Open();var a=h.Read();m.unit++;Guarded(()=>h.Switch(a,1),"changed");
            var b=m.Open().Read();Guarded(()=>new Draft(a,1).Import(a,b,1),"backup");m.Clean();
        });
        Test("disabled, out-of-range, last enabled and active slots",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            Guarded(()=>h.Switch(x,2),"enabled");Guarded(()=>h.Switch(x,6),"profile");Guarded(()=>h.Switch(x,-1),"profile");
            Guarded(()=>new Draft(x,1){Enabled=false}.Plan(x),"at least one");
            m.Enable(2);m.mode=1;var a=h.Read();Guarded(()=>new Draft(a,1){Enabled=false}.Plan(a),"disabling");m.Clean();
        });
        Test("invalid DPI index/step, controls, no left or right click, lower polling",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=new Draft(x,1);d.P[2]=4;Guarded(()=>d.Plan(x),"DPI");
            d=new Draft(x,1);d.P[3]++;Guarded(()=>d.Plan(x),"DPI");d=new Draft(x,1);Name(d.P,"\n");Guarded(()=>d.Plan(x),"name");
            for(int i=0;i<2;i++){d=new Draft(x,1);d.Set(i,new byte[]{144,0,0,0});Guarded(()=>d.Plan(x),"click");}
            m.s[1][0]=2;Seal(m.s[1]);x=h.Read();Guarded(()=>h.Switch(x,1),"1,000");Expect(new Draft(x,1).Plan(x).S[1][0]==1,"rate");m.Clean();
        });
        Test("bad sequence, space exhaustion, unsafe relocation, length and protected pages",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=Edit(x,2,true);d.Extra[7]=new byte[]{67,0,4,255};
            Guarded(()=>d.Plan(x),"invalid key");
            d=new Draft(x,2);for(int i=0;i<5;i++)d.Extra[i+3]=LongSequence(i+4);
            Guarded(()=>d.Plan(x),"sequence"); // 5 distinct sequences exceed all nine available pages.
            var src=x.Copy();new byte[]{0,7,0,0}.CopyTo(src.S[1],44);src.S[7][0]=66;Seal(src.S[1]);
            Guarded(()=>new Draft(x,2).Import(x,src,1),"macro");
            var plan=Edit(x,2,false).Plan(x);plan.S[6][0]^=1;Guarded(()=>h.Save(x,plan,2,folder),"sequence");
            for(int i=7;i<16;i++)x.S[i][1]=0;Guarded(()=>x.FreePage(),"free sequence");m.Clean();
        });
        Test("backup damage, truncated files and no overwrites",delegate{
            var x=new Mouse().Open().Read();string path=x.Backup(folder,"test");
            Fails<IOException>(()=>x.SaveFile(path),"");var b=File.ReadAllBytes(path);b[2111]^=32;
            File.WriteAllBytes(path+".bad",b);Guarded(()=>ImageData.Load(path+".bad"),"checksum");
            File.WriteAllBytes(path+".partial",b.Take(4040).ToArray());Guarded(()=>ImageData.Load(path+".partial"),"checksum");
            Expect(x.Same(ImageData.Load(path)),"original backup damaged");
        });
        Test("stale directory, target, mode, active selection, unrelated page and identity mid-read",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();m.Enable(4);Guarded(()=>h.Switch(x,1),"slot list");
            x=h.Read();Name(m.s[1],"Changed");Guarded(()=>h.Switch(x,1),"changed");
            x=h.Read();m.mode=1;Guarded(()=>h.Switch(x,1),"switched");x=h.Read();m.selected=4;Guarded(()=>h.Switch(x,1),"switched");
            x=h.Read();m.s[12][0]=9;Guarded(()=>h.Save(x,Edit(x,2,true).Plan(x),2,folder),"changed");
            m.before=(op,p)=>{if(op==0x50&&p[1]==15&&p[3]==239)m.unit++;};Guarded(()=>h.Read(),"changed");m.Clean();
        });
        Test("wrong mode and slot readback after switch",delegate{
            var m=new Mouse{ignoreMode=true};var h=m.Open();Guarded(()=>h.Switch(h.Read(),1),"mode");
            m.Enable(2);m.mode=1;m.ignoreSelect=true;Guarded(()=>h.Switch(h.Read(),2),"switched");VerifyOrder(m);
        });
    }
    static void Faults(){
        Test("backup failure blocks writes",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            File.WriteAllText(folder,"ordinary file");Fails<IOException>(()=>h.Save(x,Edit(x,2,true).Plan(x),2,folder),"");m.Clean();
        });
        foreach(int fault in new[]{0x60,0x70,0x80})Test("lost response during write "+fault.ToString("X2"),delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();
            m.after=(op,p)=>{if(op==fault)throw new TimeoutException("fixture timeout");};
            var e=Fails<IOException>(()=>h.Save(x,Edit(x,2,true).Plan(x),2,folder),"fixture timeout");
            VerifyBefore(x);Expect(e.Message.Contains(Files()[0])&&m.started.SequenceEqual(new[]{7})&&m.committed.Count==(fault==128?1:0),"repeated or unguarded write");
        });
        Test("interrupted second sequence page leaves profile and directory untouched",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=new Draft(x,2){Enabled=true};
            d.Extra[4]=LongSequence(4);
            m.before=(op,p)=>{if(op==0x70&&m.sector>=7&&m.started.Count==2)throw new TimeoutException("second macro page");};
            Fails<IOException>(()=>h.Save(x,d.Plan(x),2,folder),"second macro page");
            Expect(m.started.Count==2&&m.started.All(p=>p>=7)&&m.committed.Count==1,"retried or wrote profile");
            Expect(Enumerable.Range(0,7).All(p=>m.s[p].SequenceEqual(x.S[p])),"original settings changed");
            VerifyBefore(x);
        });
        Test("changed first page during second write blocks the new profile pointer",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var d=new Draft(x,2){Enabled=true};
            d.Extra[4]=LongSequence(4);
            m.after=(op,p)=>{if(op==128&&m.committed.Count==2)m.s[7][5]^=1;};
            Fails<IOException>(()=>h.Save(x,d.Plan(x),2,folder),"changed during save");
            VerifyBefore(x);VerifyOrder(m,7,8);
        });
        Test("sector verification fails before directory activation",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();m.after=(op,p)=>{if(op==128)m.s[2][2]^=1;};
            Fails<IOException>(()=>h.Save(x,Edit(x,2,false).Plan(x),2,folder),"expected bytes");VerifyBefore(x);VerifyOrder(m,2);
        });
        Test("foreign change between bank and slot writes",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();m.after=(op,p)=>{if(op==128)Name(m.s[2],"Unexpected");};
            Fails<IOException>(()=>h.Save(x,Edit(x,2,true).Plan(x),2,folder),"changed during save");VerifyBefore(x);VerifyOrder(m,7);
        });
        Test("mode change detected after save with original backup",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();m.after=(op,p)=>{if(op==128)m.mode=1;};
            Fails<IOException>(()=>h.Save(x,Edit(x,1,false).Plan(x),1,folder),"backup");VerifyBefore(x);VerifyOrder(m,1);
        });
    }
    // Additional adversarial interleavings. A warning means the guard failed to
    // stop a write in this model, even when the full verification later failed.
    static int warnings;
    static void Probe(string label,Func<bool> rejectedSafely) {
        folder=Path.Combine(root,"probe-"+label);
        bool safe=rejectedSafely();
        if(!safe)warnings++;
        Console.WriteLine((safe?"PASS guard ":"WARN guard ")+label);
    }
    static void Interleavings(){
        Probe("low-battery",delegate{
            var m=new Mouse();Exchange fake=delegate(byte ix,byte op,byte[] p){var r=m.Reply(ix,op,p);if(ix==6)r[0]=5;return r;};
            var h=new Device(fake);var x=h.Read();
            try{h.Save(x,Edit(x,1,false).Plan(x),1,folder);}catch(InvalidDataException){return m.writeCalls==0;}return false;
        });
        Probe("disable-mid-switch",delegate{
            var m=new Mouse{mode=1};m.Enable(2);var h=m.Open();var x=h.Read();
            var d=Edit(x,2,false);d.Enabled=false;var p=d.Plan(x);
            m.after=(op,a)=>{if(op==128&&m.committed.Count==1)m.selected=2;};
            try{h.Save(x,p,2,folder);}catch(IOException){}catch(InvalidDataException){}
            return m.s[0][6]==1;
        });
        Probe("wrong-plan-firmware",delegate{
            var m=new Mouse();var h=m.Open();var x=h.Read();var p=Edit(x,1,false).Plan(x);p.Firmware="other";
            try{h.Save(x,p,1,folder);}catch(IOException){}catch(InvalidDataException){}
            return m.writeCalls==0;
        });
        Probe("changed-sequence-before-switch",delegate{
            var m=new Mouse();var h=m.Open();Tap(4).CopyTo(m.s[7],0);new byte[]{0,7,0,0}.CopyTo(m.s[1],44);
            Seal(m.s[1]);var x=h.Read();Tap(5).CopyTo(m.s[7],0);
            try{h.Switch(x,1);}catch(IOException){}catch(InvalidDataException){}
            return m.runtime.Count==0;
        });
        Probe("wrong-live-rate-after-switch",delegate{
            var m=new Mouse();Exchange fake=delegate(byte ix,byte op,byte[] p){var r=m.Reply(ix,op,p);if(ix==7&&m.mode==1)r[0]=2;return r;};
            var h=new Device(fake);var x=h.Read();
            try{h.Switch(x,1);}catch(IOException){return true;}catch(InvalidDataException){return true;}
            return false;
        });
    }
    public static int Main(string[] args) {
        fixture=File.ReadAllBytes(args.Length==0?"work/fixture.bin":args[0]);Expect(fixture.Length==4080,"fixture size");
        root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"run-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        Workflows();Guards();Faults();Interleavings();Console.WriteLine("Passed: "+passed+"   Failed: "+failed+"   Additional guard warnings: "+warnings);
        return failed==0&&warnings==0?0:1;
    }
}
}
