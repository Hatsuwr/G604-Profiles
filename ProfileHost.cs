using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using Microsoft.Win32;

[assembly: AssemblyTitle("G604 Profiles")]
[assembly: AssemblyProduct("G604 Profiles")]
[assembly: AssemblyVersion("0.9.2.0")]
[assembly: AssemblyFileVersion("0.9.2.0")]
[assembly: AssemblyInformationalVersion("0.9.2-preview")]

namespace G604 {
internal sealed class ProfileHost : IDisposable {
    readonly Application app;
    readonly object receiver=new object();
    Editor editor;
    internal SwitchOptions Options{get;private set;}
    SwitchEngine engine;
    FocusWatcher watcher;
    Forms.NotifyIcon tray;
    Forms.ContextMenuStrip menu;
    Forms.ToolStripItem pause;
    Drawing.Icon icon;
    bool paused,editing,disposed;
    string issue;
    internal bool TrayVisible{get{return tray!=null&&tray.Visible;}}
    internal bool HasEditor{get{return editor!=null;}}
    internal ProfileHost(Application application,SwitchOptions options){
        app=application;Options=options;
    }
    internal void Start(bool background){
        Configure(Options);
        if(!background){ShowEditor();return;}
        // Startup can provide a tray launcher without monitoring focus or the mouse.
        if(!Options.Enabled&&Options.Startup&&!Options.HideIcon){CreateTray();UpdateUi();}
    }
    internal void Configure(SwitchOptions next){
        // Do not start a listener or create a notification icon in editor-only mode.
        var newEngine=next.Enabled?new SwitchEngine(receiver,next,OnSwitch):null;
        FocusWatcher newFocus=null;
        if(newEngine!=null){
            try{newFocus=new FocusWatcher(newEngine.Focus);}
            catch{newEngine.Dispose();throw;}
        }
        StopSwitching();
        Options=next;engine=newEngine;watcher=newFocus;
        paused=false;issue=null;
        if(engine!=null){
            if(!next.HideIcon)CreateTray();
            SystemEvents.PowerModeChanged+=PowerChanged;
            SystemEvents.SessionSwitch+=SessionChanged;
            engine.Hold(editing);
            watcher.Refresh();
        }
        UpdateUi();
    }
    void StopSwitching(){
        if(engine!=null){
            engine.Dispose();engine=null;
            SystemEvents.PowerModeChanged-=PowerChanged;
            SystemEvents.SessionSwitch-=SessionChanged;
        }
        if(watcher!=null){watcher.Dispose();watcher=null;}
        RemoveTray();
    }
    void RemoveTray(){
        if(tray!=null){
            SystemEvents.UserPreferenceChanged-=ThemeChanged;
            SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            tray.Visible=false;tray.Dispose();tray=null;
        }
        if(menu!=null){menu.Dispose();menu=null;pause=null;}
        if(icon!=null){icon.Dispose();icon=null;}
    }
    void Post(Action a){
        if(!app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed)a();}));
    }
    void PowerChanged(object s,PowerModeChangedEventArgs e){
        if(e.Mode==PowerModes.Resume)Post(ResumeFocus);
        if(e.Mode==PowerModes.Suspend)Post(CancelPending);
    }
    void SessionChanged(object s,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionUnlock)Post(ResumeFocus);
        if(e.Reason==SessionSwitchReason.SessionLock)Post(CancelPending);
    }
    internal void CancelPending(){if(engine!=null)engine.Invalidate();}
    internal void ResumeFocus(){
        CancelPending();
        if(watcher!=null)watcher.Refresh();
    }
    internal void SetEditing(bool busy){
        editing=busy;
        if(engine==null)return;
        engine.Hold(paused||busy);
        if(!busy&&!paused)watcher.Refresh();
    }
    internal void TogglePause(){
        if(engine==null)return;
        paused=!paused;issue=null;SetEditing(editing);UpdateUi();
    }
    void OnSwitch(int slot,string error){
        issue=error;
        if(editor!=null&&slot!=0&&editor.Live!=null&&editor.Live.Unit==Options.Unit)editor.ActiveChanged(slot);
        UpdateUi();
    }
    void UpdateUi(){
        string state=paused?"Paused":issue!=null?"Check mouse":Options.Enabled?"On":"Off";
        if(tray!=null){
            if(pause!=null)pause.Text=paused?"Resume switching":"Pause switching";
            tray.Text=!Options.Enabled?"G604 Profiles":"G604 Profiles · "+(issue!=null?"Open editor to check mouse":paused?"Switching paused":"App switching on");
        }
        if(editor!=null)editor.SwitchStatus(state,issue);
    }
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);
    // A transparent monochrome outline for the notification area. The window and
    // executable keep App.ico. Draw at the requested size to align the fine strokes.
    internal static Drawing.Icon TrayGlyph(int size,bool lightTaskbar){
        var ink=lightTaskbar?Drawing.Color.FromArgb(26,26,26):Drawing.Color.White;
        using(var image=new Drawing.Bitmap(size,size,Drawing.Imaging.PixelFormat.Format32bppArgb)){
            using(var g=Drawing.Graphics.FromImage(image))
            using(var shape=new Drawing.Drawing2D.GraphicsPath())
            using(var pen=new Drawing.Pen(ink,1f))
            using(var fill=new Drawing.SolidBrush(ink)){
                g.Clear(Drawing.Color.Transparent);
                g.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode=Drawing.Drawing2D.PixelOffsetMode.Half;
                float scale=size/16f;
                float stroke=pen.Width=(float)Math.Floor(scale+.5);
                float left=(float)Math.Round(3*scale)+stroke/2;
                float top=(float)Math.Round(scale)+stroke/2;
                float divider=(float)Math.Round(7.5*scale-stroke/2)+stroke/2;
                shape.AddArc(left,top,size-2*left,8*scale,180,180);
                shape.AddArc(left,size-top-8*scale,size-2*left,8*scale,0,180);
                shape.CloseFigure();
                g.DrawPath(pen,shape);
                g.DrawLine(pen,left,divider,size-left,divider);
                g.FillRectangle(fill,7*scale,3*scale,2*scale,3*scale);
            }
            var handle=image.GetHicon();
            try{using(var borrowed=Drawing.Icon.FromHandle(handle))return (Drawing.Icon)borrowed.Clone();}
            finally{DestroyIcon(handle);}
        }
    }
    static bool LightTaskbar(){
        if(Forms.SystemInformation.HighContrast)return Drawing.SystemColors.Window.GetBrightness()>.5f;
        try{
            return Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0),1);
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
        return false;
    }
    void ThemeChanged(object s,UserPreferenceChangedEventArgs e){Post(RefreshGlyph);}
    void DisplayChanged(object s,EventArgs e){Post(RefreshGlyph);}
    void RefreshGlyph(){
        if(tray==null)return;
        var previous=icon;
        icon=TrayGlyph(Math.Max(16,Forms.SystemInformation.SmallIconSize.Width),LightTaskbar());
        tray.Icon=icon;
        if(previous!=null)previous.Dispose();
    }
    void CreateTray(){
        menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Open G604 Profiles",null,(s,e)=>Post(ShowEditor));
        if(Options.Enabled)pause=menu.Items.Add("Pause switching",null,(s,e)=>Post(TogglePause));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit",null,(s,e)=>Post(Quit));
        tray=new Forms.NotifyIcon{ContextMenuStrip=menu,Text="G604 Profiles"};
        RefreshGlyph();
        SystemEvents.UserPreferenceChanged+=ThemeChanged;
        SystemEvents.DisplaySettingsChanged+=DisplayChanged;
        tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Post(ShowEditor);};
        tray.Visible=true;
    }
    internal void ShowEditor(){
        if(disposed)return;
        if(editor==null){
            editor=new Editor(receiver,this);
            editor.W.Closed+=(s,e)=>{Dispose();app.Shutdown();};
            app.MainWindow=editor.W;
        }
        var w=editor.W;
        if(!w.IsVisible)w.Show();
        if(w.WindowState==WindowState.Minimized)w.WindowState=WindowState.Normal;
        if(!Options.Enabled&&tray!=null)RemoveTray();
        w.Activate();UpdateUi();
        if(editor.Live==null&&!editing)editor.Refresh();
    }
    internal void Settings(){
        var next=AppRulesDialog.Edit(editor.W,Options,editor.Live);
        if(next==null)return;
        var old=Options;
        try{
            next.Bind(editor.Live);
            Configure(next);
            next.Save(SwitchOptions.SettingsPath,SwitchOptions.SetStartup);
        }catch(Exception ex){
            if(Options!=old)Configure(old);
            Theme.Notice(editor.W,"App switching settings were not saved",ex.Message);
        }
    }
    internal void Quit(){
        if(editor!=null)editor.Quit();
        else {Dispose();app.Shutdown();}
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;StopSwitching();
    }

    const string WakeName=@"Local\G604Profiles-9B0D1274-Open";
    internal static bool ShouldStart(bool background,SwitchOptions config){
        return !background || config.Startup;
    }
    public static void Run(bool background){
        bool first;
        using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,WakeName,out first)){
            if(!first){if(!background)wake.Set();return;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var options=new SwitchOptions();
            string loadError=null;
            try{options=SwitchOptions.Load(SwitchOptions.SettingsPath);}
            catch(Exception ex){loadError=ex.Message;}
            if(!ShouldStart(background,options))return;
            using(var host=new ProfileHost(app,options)){
                var registration=ThreadPool.RegisterWaitForSingleObject(wake,(s,t)=>host.Post(host.ShowEditor),null,Timeout.Infinite,false);
                try{
                    app.DispatcherUnhandledException+=(s,e)=>{
                        e.Handled=true;
                        host.issue=e.Exception.Message;
                        host.UpdateUi();
                        if(host.editor!=null)host.editor.Problem(e.Exception.Message);
                    };
                    app.SessionEnding+=(s,e)=>{if(host.editor!=null)host.editor.EndSession();};
                    try{host.Start(background);}
                    catch(Exception ex){
                        if(background)return;
                        host.Configure(new SwitchOptions());host.ShowEditor();
                        loadError=ex.Message;
                    }
                    if(loadError!=null&&!background)
                        Theme.Notice(host.editor.W,"App switching is off",loadError+"\n\nOpen App switching to review the settings.");
                    app.Run();
                }finally{registration.Unregister(null);}
            }
        }
    }
}
}
