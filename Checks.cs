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
    int dpi=1600,samples=0;
    ed.Sensor.Connect=image=>new DpiMonitor.Source(null,()=>{
        Interlocked.Increment(ref samples);
        int v=Volatile.Read(ref dpi);
        if(v==0)throw new IOException("Simulated receiver disconnect");
        return v;
    });
    ed.Sensor.IntervalMs=40;
    ed.Sensor.Watch(x);WaitDpi(ed,1600);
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
    ((TextBox)boxes.Children[1]).Text="835";
    try{ed.Plan();throw new Exception("Invalid DPI was accepted");}catch(InvalidDataException){}
    ed.ShowSlot(1); if(!x.Same(ed.Plan()))throw new Exception("Leaked draft");
    string called=null;
    ed.ChooseBinding=(owner,label,old,reset)=>{called=label;return new byte[]{128,2,1,23};};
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
