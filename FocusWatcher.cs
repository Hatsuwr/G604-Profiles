using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace G604 {
internal sealed class FocusWatcher : IDisposable {
    const uint Foreground = 0x0003, OutOfContext = 0, SkipOwnProcess = 2;
    const uint QueryLimitedInformation = 0x1000;
    const int InsufficientBuffer = 122;

    delegate void WinEvent(IntPtr hook, uint kind, IntPtr window, int obj, int child, uint thread, uint time);
    // OUTOFCONTEXT calls back on the thread that installed the hook. Keep the
    // native delegate rooted even if Windows delivers an event during teardown.
    static readonly WinEvent Handler = OnEvent;
    [ThreadStatic] static Dictionary<IntPtr,FocusWatcher> watchers;
    readonly Dispatcher dispatcher;
    readonly uint ownPid, session;
    // Only Report on the dispatcher uses these buffers. Resolve each event
    // afresh since Windows can reuse process IDs.
    readonly StringBuilder windowClass=new StringBuilder(256),exePath=new StringBuilder(512);
    internal bool Paused{get;set;}
    Action<string> changed;
    IntPtr hook;
    int stopped;

    [DllImport("user32.dll", SetLastError=true)]
    static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,WinEvent proc,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetClassNameW(IntPtr window,StringBuilder name,int capacity);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid,out uint sessionId);
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,uint flags,StringBuilder name,ref int count);

    readonly Action editorActive;
    public FocusWatcher(Action<string> changed,Action editorActive=null) {
        if(changed==null)throw new ArgumentNullException("changed");
        dispatcher=Dispatcher.CurrentDispatcher;
        if(dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            throw new InvalidOperationException("The window dispatcher is shutting down.");
        this.changed=changed;this.editorActive=editorActive;
        ownPid=GetCurrentProcessId();
        if(!ProcessIdToSessionId(ownPid,out session))
            throw new InvalidOperationException("Windows could not identify the current session.");
        if(watchers==null)watchers=new Dictionary<IntPtr,FocusWatcher>();
        hook=SetWinEventHook(Foreground,Foreground,IntPtr.Zero,Handler,0,0,OutOfContext|SkipOwnProcess);
        if(hook==IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows could not watch foreground applications.");
        watchers.Add(hook,this);
        dispatcher.ShutdownStarted+=OnShutdown;
    }

    bool Stopped {
        get {return Volatile.Read(ref stopped)!=0 || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished;}
    }
    static void OnEvent(IntPtr handle,uint kind,IntPtr window,int obj,int child,uint thread,uint time) {
        FocusWatcher watcher;
        if(kind!=Foreground || window==IntPtr.Zero || watchers==null || !watchers.TryGetValue(handle,out watcher))return;
        // Run application code outside the native callback. Ignore stale events
        // if another window acquired focus before the dispatcher ran our work.
        watcher.Queue(window);
    }
    void Queue(IntPtr expected) {
        if(Stopped||Paused)return;
        try {dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{Report(expected);}));}
        catch(InvalidOperationException) { } // Dispatcher shutdown race.
    }
    public void Refresh() {
        if(Stopped)return;
        if(dispatcher.CheckAccess())Report(IntPtr.Zero);
        else Queue(IntPtr.Zero);
    }

    static readonly HashSet<string> ShellProcesses=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "LockApp.exe","LogonUI.exe","CredentialUIBroker.exe","consent.exe",
        "StartMenuExperienceHost.exe","ShellExperienceHost.exe","ShellHost.exe",
        "SearchHost.exe","SearchApp.exe","SearchUI.exe","TextInputHost.exe",
        "ScreenClippingHost.exe","TabTip.exe","GameBar.exe"
    };
    static readonly HashSet<string> TransientClasses=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","NotifyIconOverflowWindow",
        "MultitaskingViewFrame","TaskSwitcherWnd","TaskListThumbnailWnd","XamlExplorerHostIslandWindow",
        "Shell_InputSwitchTopLevelWindow","#32768","tooltips_class32","SysShadow"
    };
    string ProcessPath(uint pid) {
        using(var process=OpenProcess(QueryLimitedInformation,false,pid)) {
            if(process.IsInvalid)return null;
            var name=exePath.Clear();
            int length=name.Capacity;
            if(!QueryFullProcessImageNameW(process,0,name,ref length)) {
                if(Marshal.GetLastWin32Error()!=InsufficientBuffer)return null;
                length=32768;
                name=new StringBuilder(length);
                if(!QueryFullProcessImageNameW(process,0,name,ref length))return null;
            }
            return length>0?name.ToString():null;
        }
    }
    void Report(IntPtr expected) {
        if(Stopped||Paused)return;
        IntPtr window=GetForegroundWindow();
        if(window==IntPtr.Zero || (expected!=IntPtr.Zero && window!=expected) ||
           !IsWindowVisible(window) || IsIconic(window))return;
        uint pid,sid;
        if(GetWindowThreadProcessId(window,out pid)==0 || pid==0 || pid==ownPid ||
           !ProcessIdToSessionId(pid,out sid) || sid!=session)return;
        // All editor-owned windows, including modal dialogs, should leave
        // the manually selected slot alone.
        if(Session.IsEditor(pid)){if(editorActive!=null)editorActive();return;}
        var name=windowClass.Clear();
        if(GetClassNameW(window,name,name.Capacity)==0)return;
        string cls=name.ToString();
        if(TransientClasses.Contains(cls))return;
        string path=ProcessPath(pid);
        if(path==null)return;
        int slash=path.LastIndexOf('\\');
        if(slash<0 || slash==path.Length-1)return;
        string exe=path.Substring(slash+1);
        if(ShellProcesses.Contains(exe))return;
        // Explorer hosts the taskbar and desktop as well as real file windows.
        if(exe.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase) &&
           cls!="CabinetWClass" && cls!="ExploreWClass")return;
        uint currentPid;
        if(Stopped || GetForegroundWindow()!=window ||
           GetWindowThreadProcessId(window,out currentPid)==0 || currentPid!=pid)return;
        changed(path);
    }
    void OnShutdown(object sender,EventArgs args) {Dispose();}
    public void Dispose() {
        Interlocked.Exchange(ref stopped,1);
        if(dispatcher.CheckAccess())Detach();
        else if(!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished) {
            try {dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(Detach));}
            catch(InvalidOperationException) { } // OnShutdown owns cleanup.
        }
    }
    void Detach() {
        if(hook==IntPtr.Zero)return;
        dispatcher.ShutdownStarted-=OnShutdown;
        watchers.Remove(hook);
        UnhookWinEvent(hook);
        hook=IntPtr.Zero;
        changed=null;
    }
}
}
