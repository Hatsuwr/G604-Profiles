using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Forms=System.Windows.Forms;

namespace G604 {
// Serialise complete receiver transactions, including save and read-back. The
// monitor never holds this across a Task.Delay or a UI dispatch.
internal sealed class ReceiverLease : IDisposable {
    static readonly Mutex Gate=new Mutex(false,@"Local\"+Session.Prefix+"Receiver");
    ReceiverLease(){}
    internal static ReceiverLease Enter(){
        try{
            if(!Gate.WaitOne(TimeSpan.FromSeconds(15)))
                throw new IOException("The receiver is busy. Wait for the current operation to finish, then try again.");
        }catch(AbandonedMutexException){
            // Ownership passed to this thread. All new operations recheck the device.
            Gate.ReleaseMutex();
            throw new IOException("A receiver operation was interrupted. Refresh before continuing.");
        }
        return new ReceiverLease();
    }
    public void Dispose(){ Gate.ReleaseMutex(); }
}

// One message-only window per role, scoped to this Windows desktop. No
// listening sockets, file polling or background timer. Messages carry only
// control codes and state flags. Rules are always loaded from our own file.
internal sealed class Session : Forms.NativeWindow, IDisposable {
    internal const string Prefix="G604Profiles-9B0D1274-";
    internal enum Command { Open=1, Sync, Apply, Pause, Cancel, Refresh, Quit, Stop, State }
    internal const int Message=0x8000+0x604;
    static readonly IntPtr MessageOnly=new IntPtr(-3);
    readonly Func<Command,int,bool> receive;
    internal static bool IsSwitcher{get;private set;}

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool PostMessage(IntPtr window,int msg,IntPtr command,IntPtr value);
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr window,int msg,IntPtr command,IntPtr value,
                                           uint flags,uint timeout,out IntPtr answer);

    static string Title(bool tray){return tray?Prefix+"Switcher":Prefix+"Editor";}
    static IntPtr Find(bool tray){return FindWindowEx(MessageOnly,IntPtr.Zero,null,Title(tray));}
    static uint Pid(IntPtr window){
        uint id;
        return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out id)!=0 ? id : 0;
    }
    internal static bool IsEditor(uint processId){return processId!=0 && processId==Pid(Find(false));}
    internal static bool EditorOpen{get{return Find(false)!=IntPtr.Zero;}}
    internal static bool Send(bool tray,Command command,int value=0){
        var w=Find(tray);
        if(w==IntPtr.Zero)return false;
        if(command==Command.Open||command==Command.Quit){
            uint pid=Pid(w);
            if(pid!=0)AllowSetForegroundWindow(pid);
        }
        return PostMessage(w,Message,new IntPtr((int)command),new IntPtr(value));
    }

    Session(bool tray,Func<Command,int,bool> receive){
        this.receive=receive;
        CreateHandle(new Forms.CreateParams{Caption=Title(tray),Parent=MessageOnly});
    }
    internal static Session Join(bool tray,Func<Command,int,bool> receive){
        IsSwitcher=tray;
        using(var gate=new Mutex(false,@"Local\"+Prefix+"Launch")){
            try{
                if(!gate.WaitOne(5000))throw new IOException("G604 Profiles is already starting.");
            }catch(AbandonedMutexException){}
            try{
                if(Find(tray)!=IntPtr.Zero){
                    if(!tray)Send(false,Command.Open);
                    return null;
                }
                return new Session(tray,receive);
            }finally{gate.ReleaseMutex();}
        }
    }
    protected override void WndProc(ref Forms.Message m){
        if(m.Msg!=Message){base.WndProc(ref m);return;}
        try{
            var command=(Command)unchecked((int)m.WParam.ToInt64());
            m.Result=receive(command,unchecked((int)m.LParam.ToInt64()))?new IntPtr(1):IntPtr.Zero;
        }catch(Exception e){
            System.Diagnostics.Trace.WriteLine(e.Message);
            m.Result=IntPtr.Zero;
        }
    }
    internal static void Launch(string arg){
        var info=new System.Diagnostics.ProcessStartInfo(Assembly.GetExecutingAssembly().Location,arg);
        info.UseShellExecute=false;
        using(var child=System.Diagnostics.Process.Start(info)){
            if(child==null)throw new IOException("G604 Profiles could not start.");
        }
    }
    // Only the editor waits for a reply. The switcher always posts to the
    // editor asynchronously, including while a settings dialog is open.
    internal static void Sync(bool enabled,bool apply){
        var w=Find(true);
        if(w==IntPtr.Zero){
            if(!enabled)return;
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\"+Prefix+"Ready")){
                ready.Reset();
                Launch("--switcher");
                if(!ready.WaitOne(6000))throw new IOException("The background switcher did not start.");
                w=Find(true);
            }
            if(w==IntPtr.Zero)throw new IOException("The background switcher could not load the app rules.");
            apply=false;
        }
        IntPtr answer;
        if(SendMessageTimeout(w,Message,new IntPtr((int)(apply?Command.Apply:Command.Sync)),
            new IntPtr(enabled?1:0),0x0001|0x0002,4000,out answer)==IntPtr.Zero||answer==IntPtr.Zero)
            throw new IOException("Could not confirm the background switcher's settings.");
    }
    internal static void Ready(){
        EventWaitHandle ready;
        if(EventWaitHandle.TryOpenExisting(@"Local\"+Prefix+"Ready",out ready))
            using(ready)ready.Set();
    }
    public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}
}
}
