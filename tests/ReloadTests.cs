using System;
using BimTd.Loader;
class ReloadTests
{
    sealed class Fake : IRuntime
    {
        public bool Running; public bool Active; public bool FailStart; public bool FailStop; public int Starts, Stops;
        public bool IsRunning { get { return Running; } }
        public void Start() { Starts++; Active = true; if (FailStart) throw new Exception("start failure"); }
        public void Stop() { Stops++; if(FailStop) throw new Exception("stop failure"); Active=false; Running=false; }
        public void Connect() { Running=true; }
    }
    static void Check(bool ok, string name) { if(!ok)throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Main()
    {
        var old = new Fake { Running=true, Active=true }; var next = new Fake(); var slot = new RuntimeSlot(old);
        slot.Replace(next); Check(slot.Current==next && next.Active && next.Running && !old.Active, "connected replacement");
        old = new Fake {Active=true}; next=new Fake(); slot=new RuntimeSlot(old);slot.Replace(next);
        Check(!next.Running && next.Active, "disconnected stays disconnected");
        old=new Fake {Running=true, Active=true};next=new Fake {FailStart=true};slot=new RuntimeSlot(old);
        try {slot.Replace(next);throw new Exception("missing failure");} catch(InvalidOperationException){}
        Check(slot.Current==old && old.Active && old.Running && old.Starts==1 && !next.Active, "failed startup restores old runtime");
        old=new Fake {Running=true,Active=true,FailStop=true}; next=new Fake(); slot=new RuntimeSlot(old);
        try {slot.Replace(next);throw new Exception("missing stop failure");} catch(InvalidOperationException){}
        Check(slot.Current==old && next.Starts==0, "stop failure never starts candidate");
        old=new Fake {Active=true};next=new Fake {FailStart=true,FailStop=true};slot=new RuntimeSlot(old);
        try {slot.Replace(next);throw new Exception("missing cleanup failure");} catch(InvalidOperationException){}
        Check(!old.Active && old.Starts==0 && slot.IsFaulted, "failed candidate cleanup does not start a second runtime");
        try {slot.Replace(new Fake());throw new Exception("faulted reload allowed");} catch(InvalidOperationException){}
        Check(slot.Current==next, "failed cleanup blocks further reload and retains handle for shutdown");
    }
}
