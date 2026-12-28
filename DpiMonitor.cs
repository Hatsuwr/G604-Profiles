using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace G604 {
// A live reading belongs to the mouse, never to a saved profile or an edit.
internal sealed class DpiMonitor {
    readonly object receiver;
    readonly Dispatcher dispatcher;
    readonly Action<int> show;
    internal Action<int> ActiveSlot{get;set;}
    volatile int session;
    ImageData watched;
    public volatile int IntervalMs=250;

    // Inject a simulated source for the offline WPF checks.
    internal sealed class Source : IDisposable {
        readonly IDisposable connection;
        public readonly Func<int> Read;
        public readonly Func<int> Active;
        public Source(IDisposable handle,Func<int> read,Func<int> active=null){connection=handle;Read=read;Active=active;}
        public void Dispose(){if(connection!=null)connection.Dispose();}
        public static Source Open(ImageData image){
            var h=Transport.Open();
            try {var device=new Device(h.Request);return new Source(h,device.OpenDpiReader(image),device.ReadActiveSlot);}
            catch {h.Dispose();throw;}
        }
    }
    internal Func<ImageData,Source> Connect=Source.Open;
    public DpiMonitor(object gate,Dispatcher ui,Action<int> display){
        receiver=gate;dispatcher=ui;show=display;
    }
    public void Watch(ImageData image){
        dispatcher.VerifyAccess();
        // Visibility and state changes can describe the same live session.
        if(ReferenceEquals(watched,image))return;
        watched=image;
        int id=++session;
        show(0);
        if(image!=null)Task.Run(()=>ReadLoop(id,image));
    }
    void Post(int id,int value){
        if(id!=session||dispatcher.HasShutdownStarted)return;
        dispatcher.BeginInvoke(new Action(()=>{if(id==session)show(value);}));
    }
    void PostSlot(int id,int slot){
        if(id!=session||dispatcher.HasShutdownStarted)return;
        dispatcher.BeginInvoke(new Action(()=>{if(id==session&&ActiveSlot!=null)ActiveSlot(slot);}));
    }
    async Task ReadLoop(int id,ImageData image){
        int previous=0;
        while(id==session){
            try {
                Source sensor;
                lock(receiver)using(ReceiverLease.Enter()){
                    if(id!=session)return;
                    sensor=Connect(image);
                }
                using(sensor){
                    int count=0,prior=-1;
                    while(id==session){
                        int value;
                        int slot=-1;
                        lock(receiver)using(ReceiverLease.Enter()){
                            if(id!=session)return;
                            value=sensor.Read();
                            if(sensor.Active!=null&&count++%((IntervalMs<=250)?4:2)==0)slot=sensor.Active();
                        }
                        if(slot>=0&&prior!=slot&&!dispatcher.HasShutdownStarted){
                            prior=slot;
                            PostSlot(id,slot);
                        }
                        if(previous!=value){Post(id,value);previous=value;}
                        await Task.Delay(IntervalMs).ConfigureAwait(false);
                    }
                }
            }catch(Exception ex){
                // A sleeping or disconnected sensor must not wipe a draft or
                // leave the last reading displayed as the current sensitivity.
                System.Diagnostics.Trace.WriteLine(ex.Message);
                if(previous!=0){Post(id,0);previous=0;}
            }
            if(id==session)await Task.Delay(3000).ConfigureAwait(false);
        }
    }
}
}
