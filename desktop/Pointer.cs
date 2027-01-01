using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace EdgeFlow;
internal static class Native {
    internal delegate nint HookProc(int code,nint msg,nint data);
    [DllImport("user32",SetLastError=true)]internal static extern nint SetWindowsHookEx(int id,HookProc fn,nint mod,int thread);
    [DllImport("user32")]internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("kernel32",CharSet=CharSet.Unicode)]internal static extern nint GetModuleHandle(string? name);
    [DllImport("user32")]internal static extern nint CallNextHookEx(nint hook,int code,nint msg,nint data);
    [DllImport("user32")] internal static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] internal static extern bool SetCursorPos(int x,int y);
    [DllImport("user32")] internal static extern nint SetCursor(nint h);
    [DllImport("user32")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32")] internal static extern bool GetClientRect(nint h,out Rect r);
    [DllImport("user32")] internal static extern bool IsZoomed(nint h);
    [DllImport("user32")] internal static extern int GetClassName(nint hwnd,System.Text.StringBuilder name,int len);
    [DllImport("user32")] internal static extern bool RegisterHotKey(nint hwnd,int id,uint mods,int key);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32")] internal static extern bool RegisterRawInputDevices(InputDevice[] dev,uint n,uint size);
    [DllImport("user32")] internal static extern uint GetRawInputData(nint h,uint cmd,byte[] buf,ref uint size,uint header);
    [StructLayout(LayoutKind.Sequential)]internal struct InputDevice { public ushort Page,Usage;public uint Flags;public nint Target;}
    [StructLayout(LayoutKind.Sequential)]internal struct Rect {public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)]internal struct Info {public Point Pt;public uint Data,Flags,Time;public nint Extra;}
}
internal sealed class Anchor : Form {
    public Anchor() {
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
        // Minimal hit target for WM_SETCURSOR. A fully zero-alpha window would be click-through.
        ShowInTaskbar=false;TopMost=true;BackColor=Color.Black;Opacity=1d/255;
        Size=new Size(2,2);
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {
        get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x20){Native.SetCursor(0);m.Result=1;return;}
        if(m.Msg==0x21){m.Result=3;return;}
        base.WndProc(ref m);
    }
}
// Classify clicks using the hardware clock, independent of Wi-Fi and Android scheduling.
internal sealed class LeftPress {
    public int X,Y;
    long when;
    public bool Sent;
    public void Start(int x,int y,long now,bool legacy){
        X=x;Y=y;when=now;Sent=legacy;
    }
    public bool Commit(int x,int y,long now,int slop,int hold){
        if(Sent)return false;
        double dx=x-X,dy=y-Y;
        if(now-when<hold&&dx*dx+dy*dy<slop*slop)return false;
        Sent=true;return true;
    }
}
internal sealed class Motion {
    public double X,Y;
    public int Side=-1,W,H;
    public static double Fraction(double value,int lo,int hi)=>Math.Clamp((value-lo)/(hi-lo),0,1);
    public void Enter(int side,double u,int w,int h){
        Side=side;W=w;H=h;
        X=side==0?w-9:side==2?8:u*(w-1);
        Y=side==1?h-9:u*(h-1);
    }
    public bool Move(double dx,double dy,bool holding){
        var x=X+dx;var y=Y+dy;
        X=Math.Clamp(x,0,W-1);Y=Math.Clamp(y,0,H-1);
        return !holding&&(Side==0&&x>=W || Side==1&&y>=H || Side==2&&x<0);
    }
    public double Along=> Side==1?X/(W-1):Y/(H-1);
}
// UI thread owns the routing state. No sockets, disk or blocking waits in the mouse callback.
internal sealed class Pointer : IDisposable {
    readonly Hub hub;
    readonly Form owner;
    readonly Anchor anchor=new();
    readonly Native.HookProc hookProc;
    readonly Motion motion=new();
    readonly LeftPress press=new();
    readonly byte[] buffer=new byte[128];
    readonly System.Windows.Forms.Timer timer=new(){Interval=16};
    nint hook;
    public bool Paused, FullscreenGuard=false, BackEnabled=true, SideButton=true;
    public int Threshold=12;
    public string Hotkey="";
    public bool Available {get;private set;}
    public int Active=-1;
    public bool Guarded {get;private set;}
    public Action Status=()=>{};
    public Action<string> Error=delegate{};
    int pending=-1,id,lo,hi,pressure,previous=-1;
    long until,nextPing,lastPressure,lastExit,nextCheck;
    Rectangle screen;
    Point parked;
    bool holding,dirty,exiting,sessionLocked;
    bool right,rightDrag;
    int rx,ry,wheelRemainder;
    long lastMove;
    static readonly long frameTicks=System.Diagnostics.Stopwatch.Frequency/120;
    static long Now=>Environment.TickCount64;
    public Pointer(Hub h,Form f){
        hub=h; owner=f; hookProc=OnLowLevel;
        hub.Lost=i=>{if(Active==i||pending==i)Return();};
        hub.Message=MessageFromPhone;
        bool raw=Native.RegisterRawInputDevices([new Native.InputDevice{Page=1,Usage=2,Flags=0x100,Target=f.Handle}],1,(uint)Marshal.SizeOf<Native.InputDevice>());
        if(Native.RegisterHotKey(f.Handle,100,0x4003,0x7B))Hotkey="Ctrl + Alt + F12";
        else if(Native.RegisterHotKey(f.Handle,100,0x4003,0x24))Hotkey="Ctrl + Alt + Home";
        Available=raw&&Hotkey!="";
        SystemEvents.SessionSwitch+=Session;
        SystemEvents.PowerModeChanged+=Power;
        timer.Tick+=Tick;timer.Start();
    }
    void Session(object sender,SessionSwitchEventArgs e){
        if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock){
            sessionLocked=e.Reason==SessionSwitchReason.SessionLock;Return();
        }
    }
    void Power(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Suspend)Return();}
    static bool AnyDown()=>Native.GetAsyncKeyState(1)<0||Native.GetAsyncKeyState(2)<0||Native.GetAsyncKeyState(4)<0||
        Native.GetAsyncKeyState(5)<0||Native.GetAsyncKeyState(6)<0;
    bool Fullscreen(){
        var w=Native.GetForegroundWindow();
        if(w==0||w==owner.Handle||Native.IsZoomed(w)||!Native.GetClientRect(w,out var r))return false;
        var size=Screen.FromHandle(w).Bounds;
        if(r.R<size.Width-2||r.B<size.Height-2)return false;
        var name=new System.Text.StringBuilder(96);Native.GetClassName(w,name,96);
        return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd");
    }
    void Tick(object? sender,EventArgs e){
        long now=Now;
        if(now>nextCheck){
            nextCheck=now+120;
            var g=sessionLocked||FullscreenGuard&&Fullscreen() || Screen.AllScreens.Length!=1;
            if(g!=Guarded){Guarded=g;if(g)Return();Status();}
        }
        if(now>=nextPing){
            nextPing=now+250;
            if(hub.PairSide>=0 && now>hub.PairUntil){hub.Cancel();hub.Changed();}
            foreach(var s in hub.Slots)if(s.Link is { } p){
                long idle=now-p.Last;
                if(idle>(p.Sleeping?120000:1700)){p.Dispose();if(s==Current)Return();}
                else if(!p.Sleeping||idle>15000)p.Send("PING");
            }
        }
        if(pending>=0 && (now>until || AnyDown()))Return();
        if(Active>=0){
            if(Current?.Link is not {Ready:true,Closed:false} ||
                !Native.GetCursorPos(out var pt) || Math.Abs(pt.X-parked.X)>5||Math.Abs(pt.Y-parked.Y)>5)Return();
            else {if(holding)CommitLeft();if(dirty)FlushMove();}
        }
    }
    Slot? Current=>Active<0?null:hub.Slots[Active];
    void MessageFromPhone(int index,string[] m){
        var p=hub.Slots[index].Link!;
        if(m.Length==3&&m[0]=="CAP"&&int.TryParse(m[1],out int slop)&&int.TryParse(m[2],out int hold)){
            p.Slop=Math.Clamp(slop,5,80);p.Hold=Math.Clamp(hold,250,700);
        }else if(!p.Sleeping&&m.Length==3 && m[0]=="SIZE"&&int.TryParse(m[1],out int w)&&int.TryParse(m[2],out int h)
          && w is >=160 and <=16384 && h is >=160 and <=16384){
            hub.Lost(index);p.W=w;p.H=h;p.Ready=true;hub.Changed();
        }else if(m[0]=="OFF"){
            hub.Lost(index);p.Ready=false;hub.Changed();
        }else if(m.Length==2 && int.TryParse(m[1],out int seq)&&seq==id){
            if(m[0]=="R")hub.Lost(index);
            else if(m[0]=="A"&&pending==index){
                if(Paused||Guarded||!p.Ready||Now>until||AnyDown()){Return();return;}
                pending=-1;Active=index;
                parked=new Point(index==0?screen.Left+64:index==2?screen.Right-64:screen.Left+screen.Width/2,
                    index==1?screen.Top+60:screen.Top+screen.Height/2);
                anchor.Location=new Point(parked.X-1,parked.Y-1);
                anchor.Show();
                if(!Native.SetCursorPos(parked.X,parked.Y)){Return();return;}
                Native.SetCursor(0);
                hook=Native.SetWindowsHookEx(14,hookProc,Native.GetModuleHandle(null),0);
                if(hook==0){Return();Error("无法接管鼠标，已返回电脑");return;}
                Send("M");Status();
            }
        }
    }
    public void Raw(nint h){
        if(!Available||Guarded||Paused||Active>=0||pending>=0||Now-lastExit<240||hub.PairSide>=0)return;
        if(!hub.Slots.Any(s=>s.Link is {Ready:true,Closed:false}))return;
        uint n=(uint)buffer.Length,head=(uint)(8+IntPtr.Size*2);
        if(Native.GetRawInputData(h,0x10000003,buffer,ref n,head)==uint.MaxValue||n<head+20||
            BitConverter.ToInt32(buffer)!=0||(buffer[head]&1)!=0)return;
        int dx=BitConverter.ToInt32(buffer,(int)head+12),dy=BitConverter.ToInt32(buffer,(int)head+16);
        if((dx==0&&dy==0)||!Native.GetCursorPos(out var pt)||AnyDown())return;
        var display=Screen.FromPoint(pt);
        screen=display.Bounds;
        int k=pt.X<=screen.Left+1&&dx<0?0:pt.X>=screen.Right-2&&dx>0?2:pt.Y<=screen.Top+1&&dy<0?1:-1;
        if(k<0||hub.Slots[k].Link is not {Ready:true,Closed:false} link){pressure=0;return;}
        var s=hub.Slots[k];
        var work=display.WorkingArea;
        int first=(k==1?work.Left:work.Top)+26;
        int last=(k==1?work.Right:Math.Min(work.Bottom,screen.Bottom-36))-26;
        lo=first+(last-first)*s.Start/100;hi=first+(last-first)*s.End/100;
        int pos=k==1?pt.X:pt.Y;
        if(pos<lo||pos>hi||lo>=hi){pressure=0;return;}
        if(Now-lastPressure>160||previous!=k)pressure=0;
        previous=k;lastPressure=Now;
        pressure+=Math.Min(8,Math.Abs(k==1?dy:dx));
        if(pressure<Threshold)return;
        pressure=0;
        if(FullscreenGuard&&Fullscreen())return;
        pending=k;until=Now+350;id++;motion.Enter(k,Motion.Fraction(pos,lo,hi),link.W,link.H);
        link.Send($"E {id} {(int)motion.X} {(int)motion.Y}");
    }
    void Send(string type,int data=0){
        dirty=false;
        Current?.Link?.Send($"{type} {id} {(int)motion.X} {(int)motion.Y} {data}");
    }
    void CommitLeft(){
        if(Current?.Link is { } p&&press.Commit((int)motion.X,(int)motion.Y,Now,p.Slop,p.Hold)){
            p.Send($"D {id} {press.X} {press.Y} 1");Send("M");
        }
    }
    void FlushMove(){
        long t=System.Diagnostics.Stopwatch.GetTimestamp();
        if(t-lastMove<frameTicks)return;
        lastMove=t;Send("M");
    }
    void DeferExit(){
        if(exiting)return;exiting=true;
        owner.BeginInvoke(()=>Return());
    }
    nint OnLowLevel(int code,nint msg,nint data){
        if(code<0||Active<0)return Native.CallNextHookEx(hook,code,msg,data);
        if(exiting)return 1;
        var info=Marshal.PtrToStructure<Native.Info>(data);
        if((info.Flags&1)!=0)return Native.CallNextHookEx(hook,code,msg,data);
        switch((int)msg){
            case 0x200:
                if(!Native.GetCursorPos(out var actual)){DeferExit();break;}
                double scale=hub.Slots[Active].Speed/100.0*Math.Max(motion.W,motion.H)/Math.Max(screen.Width,screen.Height);
                if(motion.Move((info.Pt.X-actual.X)*scale,(info.Pt.Y-actual.Y)*scale,holding||right)){DeferExit();break;}
                if(holding)CommitLeft();
                if(right&&!rightDrag&&Math.Max(Math.Abs(motion.X-rx),Math.Abs(motion.Y-ry))>=Math.Max(10,Math.Min(motion.W,motion.H)*.013)){
                    rightDrag=true;Current?.Link?.Send($"D {id} {rx} {ry} 0");
                    Send("M");break;
                }
                dirty=true;FlushMove();break;
            case 0x201:
                if(!holding&&!right&&Current?.Link is { } p){
                    holding=true;press.Start((int)motion.X,(int)motion.Y,Now,p.Hold==0);
                    if(press.Sent)Send("D");
                }break;
            case 0x202:
                if(holding){
                    holding=false;
                    if(press.Sent)Send("U");
                    else {Current?.Link?.Send($"T {id} {press.X} {press.Y} 0");dirty=true;}
                }break;
            case 0x204: if(!holding&&!right){right=true;rx=(int)motion.X;ry=(int)motion.Y;}break;
            case 0x205:
                if(right){if(rightDrag)Send("U");else if(BackEnabled)Send("B");}
                right=rightDrag=false;break;
            case 0x20A:
                if(!holding&&!right){
                    wheelRemainder+=(short)(info.Data>>16);
                    if(Math.Abs(wheelRemainder)>=120){
                        Send("W",wheelRemainder/120*120);wheelRemainder%=120;
                    }
                }break;
            case 0x20C: if(SideButton)DeferExit();break;
        }
        return 1;
    }
    public void Return(){
        int k=Active>=0?Active:pending;bool move=Active>=0;
        Active=pending=-1;exiting=holding=dirty=right=rightDrag=false;pressure=wheelRemainder=0;lastExit=Now;
        if(hook!=0){Native.UnhookWindowsHookEx(hook);hook=0;}
        if(k<0)return;
        hub.Slots[k].Link?.Send($"L {id}");
        anchor.Hide();
        if(move){
            int v=lo+(int)Math.Round((hi-lo)*motion.Along);
            Native.SetCursorPos(k==1?v:k==0?screen.Left+8:screen.Right-9,k==1?screen.Top+8:v);
        }
        Status();
    }
    public void Dispose(){
        timer.Stop();Return();SystemEvents.SessionSwitch-=Session;SystemEvents.PowerModeChanged-=Power;
        Native.UnregisterHotKey(owner.Handle,100);
        Native.RegisterRawInputDevices([new Native.InputDevice{Page=1,Usage=2,Flags=1,Target=0}],1,(uint)Marshal.SizeOf<Native.InputDevice>());
        anchor.Dispose();timer.Dispose();
    }
}
