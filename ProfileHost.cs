using System;
using System.IO;
using System.Windows;
using System.Reflection;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using Microsoft.Win32;
using Command=G604.Session.Command;

[assembly: AssemblyTitle("G604 Profiles")]
[assembly: AssemblyProduct("G604 Profiles")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]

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
    bool paused,editing,disposed,stopping;
    string issue;
    internal ProfileHost(Application application,SwitchOptions options){
        app=application;Options=options;
    }
    internal void StartSwitcher(){
        Configure(Options);
        // Startup can provide a tray launcher without monitoring focus or the mouse.
        if(!Options.Enabled&&Options.Startup&&!Options.HideIcon){CreateTray();UpdateUi();}
    }
    internal void Configure(SwitchOptions next){
        // Do not start a listener or create a notification icon in editor-only mode.
        var newEngine=next.Enabled?new SwitchEngine(receiver,next,OnSwitch):null;
        FocusWatcher newFocus=null;
        if(newEngine!=null){
            try{newFocus=new FocusWatcher(newEngine.Focus,newEngine.Invalidate);}
            catch{newEngine.Dispose();throw;}
        }
        StopSwitching();
        Options=next;engine=newEngine;watcher=newFocus;
        paused=false;issue=null;
        if(engine!=null){
            if(!next.HideIcon)CreateTray();
            SystemEvents.PowerModeChanged+=PowerChanged;
            SystemEvents.SessionSwitch+=SessionChanged;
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
    void CancelPending(){if(engine!=null)engine.Invalidate();}
    internal void ResumeFocus(){
        CancelPending();
        if(watcher!=null)watcher.Refresh();
    }
    internal void SetEditing(bool busy){
        editing=busy;
        // The receiver lease prevents overlap even if a notification arrives
        // late. No permanent "busy" latch survives a crashed editor.
        if(Options.Enabled)Session.Send(true,busy?Command.Cancel:Command.Refresh);
    }
    internal void TogglePause(){
        if(!Session.IsSwitcher){
            if(!Session.Send(true,Command.Pause)){
                issue="Switcher unavailable. Reapply the app rules to restart it.";UpdateUi();
            }
            return;
        }
        if(engine==null)return;
        paused=!paused;issue=null;
        watcher.Paused=paused;
        engine.Hold(paused);
        if(!paused)watcher.Refresh();
        UpdateUi();
    }
    void OnSwitch(int slot,string error){
        if(issue==error)return;
        issue=error;
        UpdateUi();
    }
    void UpdateUi(){
        string state=paused?"Paused":issue!=null?"Check mouse":Options.Enabled?"On":"Off";
        if(tray!=null){
            if(pause!=null)pause.Text=paused?"Resume switching":"Pause switching";
            tray.Text=!Options.Enabled?"G604 Profiles":"G604 Profiles · "+(issue!=null?"Open editor to check mouse":paused?"Switching paused":"App switching on");
        }
        if(editor!=null)editor.SwitchStatus(state,issue);
        if(Session.IsSwitcher)Session.Send(false,Command.State,paused?1:issue!=null?2:0);
    }
    bool Receive(Command command,int value){
        if(disposed||stopping)return false;
        if(command==Command.Open){Post(ShowEditor);return true;}
        if(command==Command.Quit){Post(Quit);return true;}
        if(!Session.IsSwitcher){
            if(command!=Command.State||!Options.Enabled)return false;
            paused=value==1;
            issue=value==2?"Automatic switching failed. Wake the mouse and check the active slot and rules.":null;
            UpdateUi();return true;
        }
        switch(command){
            case Command.Sync:
            case Command.Apply:
                if(value==0){Stop();return true;}
                if(command==Command.Apply||!Options.Enabled){
                    var next=SwitchOptions.Load(SwitchOptions.SettingsPath);
                    if(!next.Enabled)return false;
                    Configure(next);
                }else UpdateUi();
                return true;
            case Command.Cancel: CancelPending();return true;
            case Command.Refresh: ResumeFocus();return true;
            case Command.Pause: TogglePause();return true;
            case Command.Stop: Stop();return true;
            default:return false;
        }
    }
    void Stop(){
        if(stopping)return;
        stopping=true;StopSwitching();
        // Let the Win32 message return before destroying its window.
        Post(()=>app.Shutdown());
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
        if(disposed||stopping)return;
        if(Session.IsSwitcher){
            if(!Session.Send(false,Command.Open))Session.Launch("");
            return;
        }
        if(editor==null){
            editor=new Editor(receiver,this);
            editor.W.Closed+=(s,e)=>{
                if(editor.Quitting)Session.Send(true,Command.Stop);
                Dispose();app.Shutdown();
            };
            app.MainWindow=editor.W;
        }
        editor.Reopened();
        var w=editor.W;
        if(!w.IsVisible)w.Show();
        if(w.WindowState==WindowState.Minimized)w.WindowState=WindowState.Normal;
        w.Activate();UpdateUi();
        if(editor.Live==null&&!editing)editor.Refresh();
    }
    internal void Settings(){
        var next=AppRulesDialog.Edit(editor.W,Options,editor.Live);
        if(next==null)return;
        var old=Options;
        try{
            next.Bind(editor.Live);
            // Save() commits the file first and rolls it back if either the
            // live switcher or the login registration cannot be updated.
            next.Save(SwitchOptions.SettingsPath,on=>{
                SwitchOptions.SetStartup(on);
                try{Session.Sync(next.Enabled,true);}
                catch{SwitchOptions.SetStartup(old.Startup);throw;}
            });
            Options=next;paused=false;issue=null;UpdateUi();
        }catch(Exception ex){
            Theme.Notice(editor.W,"App switching settings were not saved",ex.Message);
        }
    }
    internal void Quit(){
        if(editor!=null)editor.Quit();
        else if(!Session.Send(false,Command.Quit))Stop();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;StopSwitching();
    }

    internal static bool ShouldStart(bool background,SwitchOptions config){
        return !background || config.Startup;
    }
    public static void Run(bool background,bool startup){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        using(var host=new ProfileHost(app,new SwitchOptions()))
        using(var session=Session.Join(background,host.Receive)){
            if(session==null)return;
            string loadError=null;
            try{host.Options=SwitchOptions.Load(SwitchOptions.SettingsPath);}
            catch(Exception ex){loadError=ex.Message;}
            app.DispatcherUnhandledException+=(s,e)=>{
                e.Handled=true;
                host.issue=e.Exception.Message;
                host.UpdateUi();
                if(host.editor!=null)host.editor.Problem(e.Exception.Message);
            };
            app.SessionEnding+=(s,e)=>{if(host.editor!=null)host.editor.EndSession();};
            if(background){
                if(startup ? !ShouldStart(true,host.Options) : !host.Options.Enabled)return;
                if(!host.Options.Enabled&&Session.EditorOpen)return;
                host.StartSwitcher();
                Session.Ready();
            }else{
                try{Session.Sync(host.Options.Enabled,false);}
                catch(Exception ex){loadError=ex.Message;}
                host.ShowEditor();
                if(loadError!=null){
                    host.issue=loadError;host.UpdateUi();
                    Theme.Notice(host.editor.W,"Check app switching",loadError+"\n\nOpen App switching to review the settings.");
                }
            }
            app.Run();
        }
    }
}
}
