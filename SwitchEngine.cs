using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace G604 {
// One dispatcher owns the queue. The receiver lock is shared with the editor.
// Superseded work checks its generation again just before a slot select.
internal sealed class SwitchEngine : IDisposable {
    readonly object receiver;
    readonly SwitchOptions options;
    readonly DispatcherTimer delay=new DispatcherTimer();
    readonly Action<int,string> report;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    int desired,failures;
    volatile int generation;
    bool busy,queued,stopped,held;
    internal Func<string,int,Func<bool>,int> Select=SelectHardware;
    internal SwitchEngine(object gate,SwitchOptions config,Action<int,string> result){
        receiver=gate;options=config.Copy();report=result;
        delay.Tick+=(s,e)=>{delay.Stop();queued=true;Dispatch();};
    }
    static int SelectHardware(string unit,int slot,Func<bool> wanted){
        using(var h=Transport.Open())return new Device(h.Request).AutoSelect(unit,slot,wanted);
    }
    void Schedule(int ms){
        delay.Stop();delay.Interval=TimeSpan.FromMilliseconds(ms);delay.Start();
    }
    public void Focus(string path){
        if(stopped||held)return;
        int target=options.Match(path);
        if(target==0||target==desired)return;
        ++generation;desired=target;failures=0;queued=false;Schedule(70);
    }
    public void Invalidate(){
        ++generation;desired=failures=0;queued=false;delay.Stop();
    }
    public void Hold(bool value){
        if(held==value)return;
        held=value;Invalidate();
    }
    void Dispatch(){
        if(stopped||held||busy||!queued||desired==0)return;
        int version=generation,target=desired;
        busy=true;queued=false;
        Task.Run(()=>{
            int slot=0;Exception error=null;
            try{
                lock(receiver)using(ReceiverLease.Enter()){
                    if(version==generation)slot=Select(options.Unit,target,()=>version==generation);
                }
            }catch(Exception ex){error=ex;}
            if(!ui.HasShutdownStarted)ui.BeginInvoke(new Action(()=>Finish(version,slot,error)));
        });
    }
    void Finish(int version,int slot,Exception error){
        busy=false;
        if(stopped||held)return;
        if(version!=generation){Dispatch();return;}
        if(error==null){
            if(slot!=0)report(slot,null);
            else desired=0;
            return;
        }
        report(0,error.Message);
        // Bounded recovery on a sleeping receiver. Never retry a failed profile save.
        int[] backoff={1500,5000,15000};
        if((error is IOException||error is TimeoutException)&&failures<backoff.Length)
            Schedule(backoff[failures++]);
        else desired=0;
    }
    public void Dispose(){stopped=true;Invalidate();}
}
}
