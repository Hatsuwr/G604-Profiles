using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.IO;
using System.Linq;
namespace G604 {
internal class Checks {
 static void CheckTray(){
    foreach(int size in new[]{16,20,24,32,40,48,64})foreach(bool light in new[]{false,true}){
        using(var icon=ProfileHost.TrayGlyph(size,light))
        using(var pixels=icon.ToBitmap()){
            Check(pixels.Width==size&&pixels.Height==size,"Incorrect tray icon size");
            int solid=0,clear=0;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                var c=pixels.GetPixel(x,y);
                if(c.A==0){clear++;continue;}
                Check(c.R==c.G&&c.G==c.B,"Colored pixel in notification icon");
                if(c.A>220){
                    Check(light?c.R<70:c.R>190,"Tray icon contrast");
                    solid++;
                }
            }
            Check(clear>size*size/2&&solid>size,"Tray silhouette or transparency missing");
        }
    }
    Console.WriteLine("Grayscale tray glyph, transparency and contrast passed at seven sizes for both taskbar themes.");
 }
 static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
 static void Pump(int ms){
    var frame=new DispatcherFrame();
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
    timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
    timer.Start();Dispatcher.PushFrame(frame);
 }
 static void Until(Func<bool> complete){
    var clock=System.Diagnostics.Stopwatch.StartNew();
    while(!complete()&&clock.ElapsedMilliseconds<3500)Pump(15);
    Check(complete(),"Timed out awaiting a switch");
 }
 static System.Collections.Generic.IEnumerable<T> Controls<T>(DependencyObject parent) where T:DependencyObject{
    foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()){
        if(child is T)yield return (T)child;
        foreach(var item in Controls<T>(child))yield return item;
    }
 }
 static void ModifierTests(Editor ed,ImageData original){
    string[] names={"Left Ctrl","Left Shift","Left Alt","Left Win","Right Ctrl","Right Shift","Right Alt","Right Win"};
    var leftShift=new byte[]{128,2,0,0xe1};
    var sample=original.Copy();
    foreach(int j in new[]{4,7,20,23})leftShift.CopyTo(sample.S[1],32+j*4);
    ImageData.Seal(sample.S[1]);ed.Display(sample,1);
    var g5=((Button)ed.W.FindName("Map5")).Tag;
    foreach(string layer in new[]{"Standard","Gshift"}){
        Click(ed,layer);
        foreach(int n in new[]{5,8}){
            var button=(Button)((Button)ed.W.FindName("Map"+n)).Tag;
            Check(((TextBlock)button.Content).Text=="Left Shift","issue #1 label "+n);
        }
    }
    Check(ed.Plan().Same(sample),"Viewing modifier keys changed their encoding");
    Check(g5==((Button)ed.W.FindName("Map5")).Tag,"Rebuilt assignment row on layer change");
    for(int i=0;i<8;i++){
        var direct=new byte[]{128,2,0,(byte)(0xe0+i)};
        var mask=new byte[]{128,2,(byte)(1<<i),0};
        Check(BindingPicker.Describe(direct)==names[i],"Modifier label "+i);
        var picker=new BindingPicker.Picker(null,"G5",direct,null);
        var boxes=Controls<ComboBox>(picker).ToArray();
        var accept=Controls<Button>(picker).Single(b=>Object.Equals(b.Content,"Apply to draft"));
        Check((string)boxes[0].SelectedItem=="Modifier key"&&boxes[1].SelectedItem.ToString()==names[i],"Wrong key selected");
        Check(!accept.IsEnabled&&picker.Proposed().SequenceEqual(direct),"Direct usage changed on open");
        if(i==1)RenderPicker(picker,"modifier-key.png");
        boxes[1].SelectedIndex=(i+1)%8;
        Check(accept.IsEnabled&&picker.Proposed().SequenceEqual(new byte[]{128,2,0,(byte)(0xe0+(i+1)%8)}),"Direct key edit");
        picker.Close();
        picker=new BindingPicker.Picker(null,"G8",mask,null);
        var ticks=Controls<CheckBox>(picker).ToArray();
        var hint=Controls<TextBlock>(picker).Single(t=>t.Name=="AssignmentGuidance");
        Check(hint.Visibility==Visibility.Collapsed&&hint.Text.Length==0,"Shortcut hint still occupies space");
        Check(ticks.Length==8&&ticks[i].IsChecked==true&&picker.Proposed().SequenceEqual(mask),"Modifier flags changed on open");
        if(i==1)RenderPicker(picker,"modifier-flags.png");
        ticks[(i+1)%8].IsChecked=true;
        Check(picker.Proposed()[2]==(mask[2]|(1<<((i+1)%8))),"Modifier combination");
        Controls<ComboBox>(picker).First().SelectedItem="Modifier key";
        Check(hint.Visibility==Visibility.Visible&&hint.Text.Length>0,"Missing modifier guidance after changing category");
        Controls<ComboBox>(picker).Last().SelectedIndex=i;
        Check(picker.Proposed().SequenceEqual(direct),"Flag leaked into direct assignment");
        picker.Close();
    }
    foreach(byte[] raw in new[]{new byte[]{128,2,0,0xe8},new byte[]{128,2,1,0xe1}}){
        var picker=new BindingPicker.Picker(null,"G8",raw,null);
        Check(picker.Proposed().SequenceEqual(raw)&&
              (string)Controls<ComboBox>(picker).First().SelectedItem=="Keep current assignment","Lost an unsupported assignment");
        picker.Close();
    }
    Check(BindingPicker.Describe(new byte[]{128,2,1,12})=="Ctrl + I"&&
          BindingPicker.Describe(new byte[]{128,2,32,4})=="Right Shift + A"&&
          BindingPicker.Describe(new byte[]{128,2,2,0xe1})=="Left Shift"&&
          BindingPicker.Describe(new byte[]{128,2,1,0xe1})=="Ctrl + Left Shift"&&
          BindingPicker.Describe(new byte[]{144,11,0,0})=="G-Shift"&&
          BindingPicker.Describe(new byte[]{144,7,0,0})=="DPI Shift","Other key types changed");
    ed.Display(original,1);
    Check(g5==((Button)ed.W.FindName("Map5")).Tag&&ed.Plan().Same(original),"Stale editor controls");
    Console.WriteLine("Issue #1, both layers, all eight standalone keys, all modifier flags and preservation passed.");
 }
 static void SequenceTests(Editor ed,ImageData original){
    var g5=ImageData.Button(original.S[1],4);
    var unknown=new byte[]{0,6,0,5};
    var picker=new BindingPicker.Picker(null,"G5",unknown,g5);
    var type=Controls<ComboBox>(picker).First();
    Check(type.Items.Count==11&&type.Items.Contains("Key sequence")&&picker.Selection()==null,"Missing assignment options");
    // Lay out the actual category popup, including both optional entries.
    picker.ShowActivated=false;picker.Opacity=0;
    picker.Show();picker.UpdateLayout();
    var popup=(System.Windows.Controls.Primitives.Popup)type.Template.FindName("PART_Popup",type);
    var border=(Border)popup.Child;border.Opacity=0;
    type.IsDropDownOpen=true;Pump(90);
    var list=(ScrollViewer)border.Child;
    Check(popup.IsOpen&&list.ActualHeight>0&&list.ScrollableHeight==0&&list.ComputedVerticalScrollBarVisibility!=Visibility.Visible,
          "Category list needs scrolling");
    type.IsDropDownOpen=false;
    type.SelectedItem="Key sequence";
    Check(picker.Selection()==null,"Accepted empty sequence");
    Check(Controls<Sequences.TapEditor>(picker).Single().Message=="","Unexpected empty sequence prompt");
    var keys=Controls<TextBox>(picker).First();
    keys.Text="F3, 4, Enter";
    var fields=Controls<TextBox>(picker).Skip(2).ToArray();
    Check(fields.Length==6&&fields[5].Visibility==Visibility.Hidden,"Timing row count or trailing gap");
    fields[0].Text="25";fields[1].Text="100";fields[2].Text="50";fields[3].Text="350";fields[4].Text="75";
    byte[] expected={67,0,60,64,0,25,68,0,60,64,0,100,67,0,33,64,0,50,68,0,33,64,1,94,67,0,40,64,0,75,68,0,40,255};
    Check(picker.Selection().Code.SequenceEqual(expected),"Wrong waits or key order");
    type.SelectedItem="Keep current assignment";
    Check(picker.Selection()==null&&picker.Proposed().SequenceEqual(unknown),"Lost unknown macro");
    type.SelectedItem="Key sequence";
    Check(picker.Selection().Code.SequenceEqual(expected),"Lost timings when switching categories");
    keys.Text=String.Join(", ",Enumerable.Repeat("F1",16));
    Pump(60);
    var timings=Controls<Sequences.TapEditor>(picker).Single();
    var scroll=Controls<ScrollViewer>(timings).Single(v=>v.Content is StackPanel);
    Check(scroll.ScrollableHeight>0,"Missing long sequence steps");
    scroll.ScrollToEnd();Pump(60);
    var last=Controls<TextBox>(timings).Skip(2).ElementAt(30);
    double y=last.TranslatePoint(new Point(0,0),scroll).Y;
    Check(y>=0&&y+last.ActualHeight<=scroll.ActualHeight+1,"Cannot reach last hold");
    last.Text="767";Check(Sequences.Valid(picker.Selection().Code),"Last step not editable");
    picker.Close();
    picker=new BindingPicker.Picker(null,"G5",g5,g5,expected);
    type=Controls<ComboBox>(picker).First();
    Check((string)type.SelectedItem=="Key sequence"&&picker.Selection()==null,"Sequence changed on open");
    RenderPicker(picker,"key-sequence.png");
    keys=Controls<TextBox>(picker).First();
    fields=Controls<TextBox>(picker).Skip(2).ToArray();
    Check(fields[1].Text=="100"&&fields[3].Text=="350","Prior timing lost");
    foreach(string bad in new[]{"-1","2147483647","3.5","", "999999999999"}){fields[1].Text=bad;Check(picker.Selection()==null,"Invalid gap "+bad);}
    fields[1].Text="0";fields[3].Text="1000";fields[4].Text="255";
    Check(Sequences.Valid(picker.Selection().Code),"Timing boundary");
    var copy=Controls<Button>(picker).Single(b=>Object.Equals(b.Content,"Apply first row to all"));
    copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,copy));
    Check(fields[4].Text=="25"&&fields[3].Text=="0","Uniform timing shortcut");
    keys.Text="F3, 4, Ctrl+T+Z";
    Check(picker.Selection()==null,"Bad shortcut accepted");
    keys.Text="Ctrl+Shift+T, Right Alt+E";
    byte[] chord={67,3,23,64,0,25,68,3,23,67,64,8,64,0,25,68,64,8,255};
    Check(picker.Selection().Code.SequenceEqual(chord)&&Sequences.Valid(chord),"Compact modifier flags");
    keys.Text="Control+A, Shift+A, A";
    var testKeys=picker.Selection().Code;
    Check(Sequences.Describe(testKeys)=="Ctrl+A → Shift+A → a"&&testKeys[1]==1&&testKeys[10]==2&&
          testKeys[19]==0,"Modifiers must apply only to their own step");
    keys.Text="Ctrl+A, Shift+A, a";
    Check(testKeys.SequenceEqual(picker.Selection().Code),"Changing display case altered the key codes");
    var mixed=new BindingPicker.Picker(null,"G5",g5,g5,testKeys);
    Check(Controls<TextBox>(mixed).First().Text=="Ctrl+A, Shift+A, a"&&mixed.Selection()==null,
          "Reopening a sequence changed the case or staged an edit");
    Check(Controls<TextBlock>(mixed).Any(t=>t.Text=="a")&&Controls<TextBlock>(mixed).Any(t=>t.Text=="Shift+A"),
          "Wrong case in timing rows");
    RenderPicker(mixed,"sequence-case.png");
    mixed.Close();
    keys.Text="Left Control, Right Control+Shift+B";
    Check(Sequences.Describe(picker.Selection().Code)=="Ctrl → Shift+Right Ctrl+B","Control aliases");
    keys.Text="Ctrl+Control+A";
    Check(picker.Selection()==null,"Accepted duplicate modifier");
    var legacy=new byte[]{67,2,225,67,1,224,67,0,23,64,0,25,68,0,23,68,1,224,68,2,225,255};
    var prior=new BindingPicker.Picker(null,"G5",g5,g5,legacy);
    Check(prior.Selection()==null&&Controls<TextBox>(prior).First().Text=="Ctrl+Shift+T","Legacy chord changed on open");
    Controls<TextBox>(prior).First().Text="Ctrl+Shift+R";
    Check(prior.Selection().Code.SequenceEqual(new byte[]{67,3,21,64,0,25,68,3,21,255}),"Legacy edit");
    prior.Close();
    keys.Text=String.Join(", ",Enumerable.Repeat("Backspace",41));
    Check(Sequences.Valid(picker.Selection().Code)&&keys.Text.Length>300,"Long pasted text cut off");
    keys.Text=String.Join(", ",Enumerable.Repeat("F1",17));
    Check(Sequences.Valid(picker.Selection().Code),"Former step ceiling");
    fields[0].Text="1001";fields[1].Text="65537";
    var longDelay=picker.Selection().Code;
    Check(longDelay.Skip(3).Take(3).SequenceEqual(new byte[]{64,3,233})&&
          longDelay.Skip(9).Take(6).SequenceEqual(new byte[]{64,255,255,64,0,2}),"Delay encoding");
    var reopened=new BindingPicker.Picker(null,"G5",g5,g5,longDelay);
    Check(reopened.Selection()==null&&Controls<TextBox>(reopened).ElementAt(3).Text=="65537","Chained delay changed");
    reopened.Close();
    RenderPicker(picker,"sequence-long.png");
    keys.Text="Ctrl+C, Tab";
    var playback=Controls<ComboBox>(picker).Last();
    var release=Controls<TextBox>(picker).Skip(1).First();
    playback.SelectedItem="On press and release";
    Check(picker.Selection()==null,"Missing release action accepted");
    release.Text="Ctrl+V";
    fields[0].Text="50";fields[1].Text="1250";
    var split=picker.Selection().Code;
    Check(Sequences.Valid(split)&&split[21]==1,"Missing release instruction");
    reopened=new BindingPicker.Picker(null,"G5",g5,g5,split);
    Check(reopened.Selection()==null&&Controls<ComboBox>(reopened).Last().SelectedIndex==2&&
          Controls<TextBox>(reopened).ElementAt(1).Text=="Ctrl+V","Press and release readback");
    reopened.Close();
    RenderPicker(picker,"sequence-release.png");
    playback.SelectedItem="Repeat while held";
    keys.Text="F8";
    fields[0].Text="0";fields[1].Text="0";
    Check(picker.Selection()==null,"Unpaced repeat accepted");
    fields[0].Text="25";fields[1].Text="1500";
    var repeat=picker.Selection().Code;
    Check(repeat.SequenceEqual(new byte[]{67,0,65,64,0,25,68,0,65,64,5,220,2,255}),"Missing repeat interval");
    reopened=new BindingPicker.Picker(null,"G5",g5,g5,repeat);
    Check(reopened.Selection()==null&&Controls<ComboBox>(reopened).Last().SelectedIndex==1&&
          Controls<TextBox>(reopened).ElementAt(3).Text=="1500","Repeat readback");
    reopened.Close();
    RenderPicker(picker,"sequence-repeat.png");
    playback.SelectedItem="Once";
    Check(picker.Selection().Code.Length==10,"Hidden repeat controls leaked into one-shot");
    playback.SelectedIndex=2;
    Check(release.Text=="Ctrl+V","Lost release draft");
    release.Text="Ctrl+V, Enter";
    var upGap=Controls<TextBox>(picker).Skip(2).ElementAt(3);
    upGap.Text="212";
    copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,copy));
    Check(upGap.Text=="212","Copied an invisible gap onto the release sequence");
    var limited=original.Copy();
    for(int p=8;p<16;p++)limited.S[p][0]=0xa5;
    var capacity=new Draft(limited,1).CheckSpace(limited,4);
    reopened=new BindingPicker.Picker(null,"G5",g5,g5,null,capacity);
    Controls<ComboBox>(reopened).First().SelectedItem="Key sequence";
    var text=Controls<TextBox>(reopened).First();
    text.Text=String.Join(", ",Enumerable.Repeat("F1",21));
    Check(reopened.Selection()!=null,"One-page sequence rejected");
    text.Text+=", F1";
    Check(reopened.Selection()==null&&Controls<Sequences.TapEditor>(reopened).Single().Message.Contains("storage"),
          "Insufficient staging space not reported");
    text.Text="F1, F2";
    Check(reopened.Selection()!=null,"Did not recover after shortening");
    reopened.Close();
    Console.WriteLine("Chords, long waits, repeat interval, release events and available space passed.");
    type.SelectedItem="Factory default";
    Check(picker.Selection().Binding.SequenceEqual(g5),"Could not clear a staged sequence");
    picker.Close();
    var explicitZero=new byte[]{67,0,4,64,0,0,68,0,4,255};
    picker=new BindingPicker.Picker(null,"G5",unknown,g5,explicitZero);
    Check(picker.Selection()==null,"Explicit zero wait changed on open");
    picker.Close();
    var choose=ed.ChooseBinding;
    Check(!Controls<Button>(ed.W).Any(b=>Object.Equals(b.Content,"•••")),"Old assignment menu still visible");
    foreach(bool second in new[]{false,true}){
        ed.Display(original,1);if(second)Click(ed,"Gshift");
        int j=second?20:4;
        ed.ChooseBinding=(owner,label,old,reset)=>new BindingPicker.Assignment(null,testKeys);
        Click(ed,"Map5");
        var plan=ed.Plan();
        Check(testKeys.SequenceEqual(plan.Sequence(ImageData.Button(plan.S[1],j))),"Sequence staged on wrong layer");
        var button=(Button)((Button)ed.W.FindName("Map5")).Tag;
        Check(((TextBlock)button.Content).Text=="Ctrl+A → Shift+A → a","Wrong sequence case on main panel");
        ed.ChooseBinding=(owner,label,old,reset)=>{
            Check(old.Code.SequenceEqual(testKeys),"Missing draft");
            var draftPicker=new BindingPicker.Picker(null,label,old.Binding,reset,old.Code);
            Check(!Controls<Button>(draftPicker).Any(b=>Object.Equals(b.Content,"Revert input")),"Unexpected input revert");
            draftPicker.Close();
            return null;
        };
        Click(ed,"Map5");Check(ed.Plan().Same(plan)&&((Button)ed.W.FindName("Revert")).IsEnabled,
            "Cancel should retain the draft and keep slot revert available");
    }
    ed.ChooseBinding=choose;ed.Display(original,1);
    Console.WriteLine("Mixed-case sequence display, individual timings, both layers and draft preservation passed.");
 }
 static void RenderPicker(Window w,string file){
    var root=(FrameworkElement)w.Content;
    root.UpdateLayout();
    root.InvalidateMeasure();
    root.Measure(new Size(466,750));
    int height=(int)Math.Ceiling(root.DesiredSize.Height);
    root.Arrange(new Rect(0,0,466,height));root.UpdateLayout();
    var bitmap=new RenderTargetBitmap(466,height,96,96,PixelFormats.Pbgra32);
    bitmap.Render(root);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
    using(var f=File.Create(file))png.Save(f);
 }
 static void BackupTests(Editor ed,ImageData original){
    var all=new[]{1,2,3,4,5};
    var subset=new[]{1,3,5};
    Check((string)((Button)ed.W.FindName("Backup")).Content=="Back up profiles"&&
          (string)((Button)ed.W.FindName("Restore")).Content=="Restore profiles","Missing profile actions");
    foreach(var slots in new[]{all,subset,new[]{4}}){
        var dlg=Editor.BackupDialog(slots);
        var scope=slots.Length==5?"All profiles":slots.Length==1?"Slot 4":"Slots 1-3-5";
        Check(dlg.FileName.Contains(scope)&&Path.GetExtension(dlg.FileName)==".g604"&&
              dlg.DefaultExt=="g604"&&dlg.AddExtension&&dlg.OverwritePrompt&&dlg.CheckPathExists&&
              Path.GetFileName(dlg.InitialDirectory)=="Backups","Save As filename, extension or overwrite settings");
    }
    foreach(int mode in new[]{0,1,2}){
        string file=mode==0?null:mode==1?"backup.g604":"backup-slots-1-3-5.g604";
        var included=mode==2?subset:all;
        var picker=new ProfilePicker(null,original,included,file);
        var checks=Controls<CheckBox>(picker).ToArray();
        Check(checks.Length==5&&picker.Selected.SequenceEqual(included),"Wrong initial selection");
        for(int n=1;n<=5;n++)Check(checks[n-1].IsEnabled==included.Contains(n)&&
            checks[n-1].IsChecked==included.Contains(n),"Unavailable slot selectable or disabled profile omitted");
        RenderPicker(picker,mode==0?"backup-profiles.png":mode==1?"restore-profiles.png":"restore-subset.png");
        var buttons=Controls<Button>(picker).ToArray();
        var toggle=buttons.Single(b=>Object.Equals(b.Content,"Clear all"));
        var accept=buttons.Single(b=>b.IsDefault);
        Check(Object.Equals(accept.Content,mode==0?"Save as…":"Review restore…"),"Wrong profile action");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,toggle));
        Check(picker.Selected.Length==0&&!accept.IsEnabled&&Object.Equals(toggle.Content,"Select all"),"Empty selection accepted");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,toggle));
        Check(accept.IsEnabled&&picker.Selected.SequenceEqual(included),"Select all picked an unavailable slot");
        checks[0].IsChecked=false;
        int[] selected=null;
        picker.Review=slots=>{selected=slots;return false;};
        accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,accept));
        Check(selected.SequenceEqual(included.Skip(1))&&picker.Selected.SequenceEqual(selected),"Review changed the selection");
        picker.Close();
    }
    var sample=original.Copy();
    foreach(int n in new[]{2,4}){sample.S[0][n*4-2]=1;ImageData.Seal(sample.S[0]);}
    var summary=ed.RestoreSummary(sample,new[]{2,4});
    Check(summary.Contains("Slot 2")&&summary.Contains("Slot 4")&&!summary.Contains("Slot 3"),"Incorrect restore summary");
    Check(ed.Plan().Same(original),"Review modified the draft");
    Console.WriteLine("Full and partial backup selection, clear/select all, review and cancellation passed.");
 }
 static void AppTests(Editor ed,ImageData original){
    var x=original.Copy();
    x.S[0][6]=1;ImageData.Seal(x.S[0]);x.Verify();
    var cfg=new SwitchOptions{Enabled=true,Startup=true};
    cfg.Rules["chrome.exe"]=2;
    cfg.Rules[@"C:\Work\chrome.exe"]=1;
    cfg.Bind(x);
    Check(cfg.Match(@"c:\WORK\Chrome.exe")==1&&cfg.Match(@"D:\Browser\CHROME.EXE")==2&&
        cfg.Match(@"C:\Other.exe")==1,"Rule selection, exact priority or fallback failed");
    Check(SwitchOptions.Normalize("\"C:/Tools/Test.exe\"")==@"C:\Tools\Test.exe","Rule path normalization");
    foreach(string invalid in new[]{"app","..\\relative.exe","*.exe","run.exe -arg","C:\\Bad\\bad.txt",""}){
        try{SwitchOptions.Normalize(invalid);throw new Exception("Unsafe rule "+invalid);}
        catch(InvalidDataException){}
    }
    var invalidSlot=cfg.Copy();invalidSlot.Rules["foo.exe"]=4;
    try{invalidSlot.Bind(x);throw new Exception("Disabled slot was accepted");}catch(InvalidDataException){}
    var path=Path.Combine(Environment.CurrentDirectory,"test-"+Guid.NewGuid().ToString("N")+".xml");
    bool startup=false;
    try{
        cfg.Save(path,on=>startup=on);
        var loaded=SwitchOptions.Load(path);
        Check(loaded.Unit=="SIM"&&loaded.Enabled&&startup&&loaded.Startup&&loaded.Rules.Count==2,"Settings roundtrip");
        Check(SwitchOptions.Command(@"C:\A B\Mouse.exe")=="\"C:\\A B\\Mouse.exe\" --background","Startup command");
        Check(ProfileHost.ShouldStart(true,loaded)&&ProfileHost.ShouldStart(false,new SwitchOptions())&&
          !ProfileHost.ShouldStart(true,new SwitchOptions()),"Wrong startup mode");
        loaded.Enabled=false;loaded.HideIcon=true;
        try{loaded.Save(path,on=>{throw new IOException("Simulated startup failure");});throw new Exception("Expected failure");}
        catch(IOException){}
        Check(SwitchOptions.Load(path).Enabled,"Failed startup registration lost settings");
        loaded.Save(path,on=>startup=on);
        loaded=SwitchOptions.Load(path);
        Check(startup&&loaded.Startup&&loaded.HideIcon&&!loaded.Enabled&&ProfileHost.ShouldStart(true,loaded)
              &&loaded.Match("chrome.exe")==0&&loaded.Rules.Count==2,"Startup alone must retain the disabled rules");
        loaded.Startup=false;
        loaded.Save(path,on=>startup=on);
        Check(!startup&&!loaded.Startup&&!loaded.HideIcon&&loaded.Match("chrome.exe")==0&&loaded.Rules.Count==2,"Disable behavior");
        SwitchOptions applied=null;
        var dialog=AppRulesDialog.Create(null,new SwitchOptions(),null,c=>applied=c);
        var boxes=Controls<CheckBox>(dialog).ToArray();
        var start=boxes.Single(b=>b.Content.ToString().Contains("sign-in"));
        Check(start.IsEnabled&&start.IsChecked==false,"Startup must be available with switching off and no receiver");
        start.IsChecked=true;start.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,start));
        Check(boxes.Single(b=>b.Content.ToString().Contains("Hide")).IsEnabled,"Hidden startup must be available independently");
        var apply=Controls<Button>(dialog).Single(b=>Object.Equals(b.Content,"Apply"));
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,apply));
        Check(applied!=null&&applied.Startup&&!applied.Enabled&&applied.Rules.Count==0,"Saving startup required app rules");
        applied.Bind(null);applied.Save(path,on=>startup=on);
        Check(startup&&ProfileHost.ShouldStart(true,SwitchOptions.Load(path)),"Startup without device or rules did not persist");
    }finally{if(File.Exists(path))File.Delete(path);}
    Console.WriteLine("Rules, disabled slots, persistence, startup rollback and editor-only defaults passed.");
    int calls=0,result=0;
    using(var engine=new SwitchEngine(new object(),cfg,(n,error)=>{Check(error==null,"Unexpected switch failure");result=n;})){
        engine.Select=(unit,n,valid)=>{
            Interlocked.Increment(ref calls);
            Thread.Sleep(90);return valid()?n:0;
        };
        engine.Focus("other.exe");engine.Focus("chrome.exe");Until(()=>result==2);
        engine.Focus(@"C:\Tools\Chrome.exe");Pump(155);
        Check(calls==1,"Redundant switch for same target");
        engine.Focus("other.exe");Until(()=>Volatile.Read(ref calls)==2);
        result=0;engine.Focus("chrome.exe");Until(()=>result==2);
        Check(calls==3,"Superseded focus test");
        engine.Focus("other.exe");engine.Hold(true);Pump(200);
        Check(calls==3,"Pause did not cancel queued target");
        engine.Hold(false);engine.Focus("other.exe");Until(()=>result==1);
        engine.Focus("chrome.exe");
    }
    Pump(120);Check(calls==4,"Dispose did not cancel timer");
    Console.WriteLine("Rapid focus changes, superseded in-flight work, no-op focus, pause, resume and teardown passed.");
    var example=cfg.Copy();example.Rules.Remove(@"C:\Work\chrome.exe");example.Rules["firefox.exe"]=2;
    var w=AppRulesDialog.Create(null,example,x,next=>{});
    var panel=(DockPanel)w.Content;panel.Background=w.Background;
    panel.Measure(new Size(730,488));panel.Arrange(new Rect(0,0,730,488));panel.UpdateLayout();
    var pic=new RenderTargetBitmap(730,488,96,96,PixelFormats.Pbgra32);pic.Render(panel);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(pic));
    using(var f=File.Create("app-switching.png"))png.Save(f);
    ed.Display(x,1);ed.SwitchStatus("On",null);
    ((TextBox)ed.W.FindName("ProfileName")).Text="Example draft";
    ed.ActiveChanged(2);
    Check(ed.Live.Current==2&&ed.Plan().Label(1)=="Example draft"&&((Button)ed.W.FindName("Revert")).IsEnabled,"Live slot erased draft");
    var intended=ed.Plan();
    var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
    typeof(Editor).GetField("pendingSave",flags).SetValue(ed,intended);
    typeof(Editor).GetField("previous",flags).SetValue(ed,x);
    ed.Finish(null,new IOException("Preflight failure"),1,null);
    ed.Finish(null,new IOException("Receiver absent"),0,null);
    ed.Finish(x.Copy(),null,0,null);
    Check(ed.Plan().Same(intended)&&((Button)ed.W.FindName("Revert")).IsEnabled,"Failed save lost edits");
    typeof(Editor).GetField("pendingSave",flags).SetValue(ed,intended);
    typeof(Editor).GetField("previous",flags).SetValue(ed,x);
    ed.Finish(null,new IOException("Lost response"),1,null);
    ed.Finish(intended.Copy(),null,0,null);
    Check(ed.Plan().Same(intended)&&!((Button)ed.W.FindName("Revert")).IsEnabled,"Completed save mistaken for retry");
    Render(ed,"switch-enabled.png",930,550);
    Console.WriteLine("Live slot, retained edits after save failure, lost response recovery and app dialog render passed.");
 }
 static void Render(Editor ed,string file,int w,int h){
    var root=(Grid)ed.W.Content;
    root.Background=ed.W.Background;
    root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
    var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
    bmp.Render(root);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
    using(var f=File.Create(file))png.Save(f);
 }
 static void Click(Editor ed,string id){
    var button=(Button)ed.W.FindName(id);
    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
 }
 static void WaitDpi(Editor ed,int expected,int timeout=2000){
    var text=(TextBlock)ed.W.FindName("CurrentDpi");
    var goal=expected>0?expected.ToString("N0"):"—";
    var frame=new DispatcherFrame();
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
    var clock=System.Diagnostics.Stopwatch.StartNew();
    timer.Tick+=(s,e)=>{if(text.Text==goal||clock.ElapsedMilliseconds>=timeout)frame.Continue=false;};
    timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
    if(text.Text!=goal)throw new Exception("Current DPI is "+text.Text+", expected "+goal);
 }
 [STAThread]public static int Main(string[] args){
   try{
    ImageData x;
    {
      byte[] p=File.ReadAllBytes("fixture.bin");
      x=new ImageData{Unit="SIM",Firmware="21.1.14",Mode=1,Current=1,Battery=90,Rate=1000,S=Enumerable.Range(0,16).Select(i=>ImageData.Slice(p,i*255,255)).ToArray()};
    }
    CheckTray();
    var app=new Application();
    app.DispatcherUnhandledException+=(s,e)=>{Console.WriteLine(e.Exception);e.Handled=true;Environment.Exit(2);};
    var ed=new Editor();ed.Display(x,0);
    var build=(TextBlock)ed.W.FindName("AppVersion");
    var firmware=(TextBlock)ed.W.FindName("Version");
    Check(build.Text=="v"+typeof(Editor).Assembly.GetName().Version.ToString(3)&&
          build.Style==firmware.Style,"Build label or device detail style is incorrect");
    ModifierTests(ed,x);
    SequenceTests(ed,x);
    BackupTests(ed,x);
    int dpi=1600,samples=0,connections=0;
    ed.Sensor.Connect=image=>{
      Interlocked.Increment(ref connections);
      return new DpiMonitor.Source(null,()=>{
        Interlocked.Increment(ref samples);
        int v=Volatile.Read(ref dpi);
        if(v==0)throw new IOException("Simulated receiver disconnect");
        return v;
      });
    };
    ed.Sensor.IntervalMs=40;
    ed.Sensor.Watch(x);WaitDpi(ed,1600);
    for(int i=0;i<10;i++)ed.Sensor.Watch(x);
    Check(((TextBlock)ed.W.FindName("CurrentDpi")).Text==1600.ToString("N0"),"DPI blanked on repeated visibility event");
    Pump(90);Check(Volatile.Read(ref connections)==1,"Reconnected to the same sensor");
    ed.Sensor.Watch(x.Copy());WaitDpi(ed,1600);
    Check(Volatile.Read(ref connections)==2,"Did not reconnect after a new snapshot");
    Volatile.Write(ref dpi,400);WaitDpi(ed,400);
    Volatile.Write(ref dpi,1600);WaitDpi(ed,1600);
    if(((Button)ed.W.FindName("Save")).IsEnabled)throw new Exception("DPI update dirtied profile");
    foreach(var key in new[]{"Host","Mode","LiveInfo"}) if(ed.W.FindName(key)!=null)throw new Exception(key+" found");
    for(int k=4;k<=9;k++){
      var key=(Button)ed.W.FindName("Map"+k);
      var target=key.Tag as Button;
      if(target==null||!System.Windows.Automation.AutomationProperties.GetName(target).StartsWith("G"+k+","))throw new Exception("Button mapping mismatch");
    }
    if(!ed.Plan().Same(x))throw new Exception("No-op changed fixture.");
    Render(ed,"preview.png",1054,790);
    ed.ShowSlot(2); Click(ed,"Gshift");
    ((TextBox)ed.W.FindName("ProfileName")).Text="Chrome";
    ((CheckBox)ed.W.FindName("Enabled")).IsChecked=true;
    ((ComboBox)ed.W.FindName("Default")).SelectedIndex=2;
    var plan=ed.Plan();
    if(plan.Label(2)!="Chrome"||!plan.Enabled(2)||plan.S[2][1]!=2||plan.S[2][0]!=1)throw new Exception("Draft fields did not apply");
    Volatile.Write(ref dpi,3200);WaitDpi(ed,3200);
    Volatile.Write(ref dpi,0);WaitDpi(ed,0);
    Volatile.Write(ref dpi,800);WaitDpi(ed,800,5000);
    if(!ed.Plan().Same(plan)||!((Button)ed.W.FindName("Revert")).IsEnabled)throw new Exception("DPI updates lost draft");
    ed.Sensor.Watch(null);WaitDpi(ed,0);
    Thread.Sleep(100);int before=Volatile.Read(ref samples);
    Thread.Sleep(100);WaitDpi(ed,0);
    if(Volatile.Read(ref samples)!=before)throw new Exception("Sensor did not stop");
    ed.Sensor.Watch(x);WaitDpi(ed,800);
    Console.WriteLine("Live DPI updates, draft preservation, disconnect, recovery, pause and resume passed.");
    Render(ed,"draft.png",930,550);
    Click(ed,"Standard");
    var boxes=(System.Windows.Controls.Primitives.UniformGrid)ed.W.FindName("Dpis");
    var defaults=(ComboBox)ed.W.FindName("Default");
    var entry=(ComboBoxItem)defaults.Items[2];
    ((TextBox)boxes.Children[2]).Text="1850";
    Pump(30);
    Check((string)defaults.SelectionBoxItem=="1850","Collapsed default DPI still shows the previous value");
    Check(entry==defaults.SelectedItem&&(string)entry.Content=="1850"&&ImageData.Dpis(ed.Plan().S[2])[2]==1850,"DPI choice lost its selection or value");
    ((TextBox)boxes.Children[1]).Text="835";
    try{ed.Plan();throw new Exception("Invalid DPI was accepted");}catch(InvalidDataException){}
    ed.ShowSlot(1); if(!x.Same(ed.Plan()))throw new Exception("Leaked draft");
    string called=null;
        ed.ChooseBinding=(owner,label,old,reset)=>{called=label;return new BindingPicker.Assignment(new byte[]{128,2,1,23});};
    for(int layer=0;layer<2;layer++){
        Click(ed,layer==0?"Standard":"Gshift");
        for(int i=4;i<=9;i++){
            called=null;
            Click(ed,"Map"+i);
            if(called!="G"+i)throw new Exception("Map routed incorrectly");
            var preview=ed.Plan();
            var b=ImageData.Button(preview.S[1],i-1+layer*16);
            if(!b.SequenceEqual(new byte[]{128,2,1,23}))throw new Exception("Mapping to incorrect layer");
            if(layer==0&&i==5)Render(ed,"mapping-test.png",1054,790);
        }
    }
    Console.WriteLine("Editor, both layers, all 12 map targets and render checks passed.");
    ed.Sensor.Watch(null);AppTests(ed,x);app.Shutdown();return 0;
   }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
 }
}
}
