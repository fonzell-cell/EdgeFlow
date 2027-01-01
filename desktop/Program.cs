using System.Net;
using System.Net.NetworkInformation;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using QRCoder;

namespace EdgeFlow;

internal static class Program {
    [STAThread] static void Main(string[] args) {
        ApplicationConfiguration.Initialize();
        if(args.Length>0&&args[0]=="--firewall"){Environment.ExitCode=AppRule.Run(args);return;}
        if(args.Contains("--check")){Checks.Run();return;}
        if(args.Length==2&&(args[0]=="--preview"||args[0]=="--preview-help")){
            using Form f=args[0]=="--preview"?new Desk(true):new ConnectionHelp(IPAddress.Parse("192.0.2.10"),false);
            f.Show();Application.DoEvents();
            using var b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height);
            f.DrawToBitmap(b,f.ClientRectangle);b.Save(args[1]);return;
        }
        using var mutex=new Mutex(true,@"Local\EdgeFlow-Desktop-1",out bool first);
        if(!first){MessageBox.Show("越界已在运行。更新时，请先右键托盘绿色箭头，选择「退出越界」，再启动新版本。","EdgeFlow");return;}
        Application.Run(new Desk(false));
    }
}
internal sealed record Network(string Name,IPAddress IP) {
    public override string ToString()=>IP+"   ·   "+Name;
    public static Network[] All()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
        .OrderBy(n=>n.GetIPProperties().GatewayAddresses.Count==0)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses.Where(u=>Hub.Local(u.Address)&&!IPAddress.IsLoopback(u.Address))
        .Select(u=>new Network(n.Description.Contains("Wi-Fi Direct",StringComparison.OrdinalIgnoreCase)?"电脑热点 / "+n.Name:n.Name,u.Address))).ToArray();
}
internal sealed class Desk : Form {
    static Color Hex(string c)=>ColorTranslator.FromHtml("#"+c);
    static readonly Color ink=Hex("153D35"), muted=Hex("556E68"), green=Hex("146A56"), soft=Hex("E2F4EB"), line=Hex("D9E6E1");
    readonly Hub hub;
    readonly Pointer? pointer;
    readonly NotifyIcon tray;
    Network? net;
    readonly ContextMenuStrip networkMenu=new();
    readonly ToolStripMenuItem pause=new("暂停穿屏");
    readonly List<(Rectangle rect,Action callback)> areas=[];
    readonly System.Windows.Forms.Timer clock=new(){Interval=500};
    Bitmap? qr;string? cached;int qrArea;
    bool quitting,hotspotMode;
    string hint="";
    int selected=0;
    Point hover=new(-1,-1);
    float ScaleFactor=>Math.Max(.5f,ClientSize.Width/820f);
    public Desk(bool preview){
        Text="越界  ·  EdgeFlow 0.3.0";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;DoubleBuffered=true;
        BackColor=Hex("F3F7F5");Font=new Font("Microsoft YaHei UI",10);
        var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
        float scale=Math.Min(DeviceDpi/96f,Math.Min((bounds.Height-60)/610f,(bounds.Width-20)/820f));
        ClientSize=new Size((int)(820*scale),(int)(610*scale));
        networkMenu.Font=Font;
        hub=new Hub(SynchronizationContext.Current??new WindowsFormsSynchronizationContext());
        if(!preview){
            pointer=new Pointer(hub,this);
            pointer.Status=()=>Invalidate();pointer.Error=s=>{hint=s;Invalidate();};
        }
        hub.Changed=()=>{if(!IsDisposed)Invalidate();};
        var menu=new ContextMenuStrip{Font=Font};
        menu.Items.Add("设备布局",null,(_,_)=>RestoreWindow());
        menu.Items.Add("连接助手与防火墙",null,(_,_)=>{RestoreWindow();HelpConnect();});
        menu.Items.Add("立即回电脑",null,(_,_)=>pointer?.Return());
        pause.Click+=(_,_)=>Toggle();menu.Items.Add(pause);
        var guard=new ToolStripMenuItem("全屏时暂停穿屏（游戏）"){CheckOnClick=true};
        guard.CheckedChanged+=(_,_)=>{if(pointer!=null)pointer.FullscreenGuard=guard.Checked;};
        menu.Items.Add(guard);
        menu.Items.Add("退出越界",null,(_,_)=>{quitting=true;Close();});
        tray=new NotifyIcon{Icon=Icon,Text="越界 · 双击打开",Visible=!preview,ContextMenuStrip=menu};
        tray.DoubleClick+=(_,_)=>RestoreWindow();
        if(preview)net=new Network("Wi-Fi",IPAddress.Parse("192.0.2.10"));
        else{Activated+=(_,_)=>RefreshNet();RefreshNet();}
        clock.Tick+=(_,_)=>{if(Visible&&(hub.PairSide>=0||hub.Slots[selected].Link!=null))Invalidate();};
        clock.Start();
        FormClosing+=(_,e)=>{
            if(!quitting&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;hub.Cancel();Hide();
                if(!trayShown){tray.ShowBalloonTip(2600,"越界仍在运行","双击绿色箭头打开，右键可暂停或退出。",ToolTipIcon.Info);trayShown=true;}
            }
        };
        FormClosed+=(_,_)=>{clock.Stop();pointer?.Dispose();hub.Dispose();tray.Visible=false;tray.Dispose();qr?.Dispose();};
    }
    bool trayShown;
    void SelectAdapter(){
        if(hub.Address!=null){
            if(MessageBox.Show(this,"切换网卡会结束当前连接和配对，继续吗？","切换网卡",MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Stop();
        }
        RefreshNet();
        networkMenu.Items.Clear();
        foreach(var n in Network.All()){
            var item=new ToolStripMenuItem(n.ToString()){Checked=n==net};
            item.Click+=(_,_)=>{net=n;hint="";Invalidate();};
            networkMenu.Items.Add(item);
        }
        if(networkMenu.Items.Count==0)networkMenu.Items.Add("未找到网卡 · 打开连接助手",null,(_,_)=>HelpConnect());
        networkMenu.Show(this,new Point((int)(47*ScaleFactor),(int)(177*ScaleFactor)));
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x00ff)pointer?.Raw(m.LParam);
        if(m.Msg==0x0312)pointer?.Return();
        base.WndProc(ref m);
    }
    void RestoreWindow(){pointer?.Return();Show();WindowState=FormWindowState.Normal;Activate();}
    void HelpConnect(){
        if(pointer==null)return;
        bool saved=pointer.Paused;pointer.Paused=true;pointer.Return();
        try{using var help=new ConnectionHelp(hub.Address??net?.IP,hub.Listening);help.ShowDialog(this);}
        finally{pointer.Paused=saved;RefreshNet();Invalidate();}
    }
    void RefreshNet(){
        if(hub.Address!=null)return;
        var list=Network.All();var next=list.FirstOrDefault(n=>n.IP.Equals(net?.IP))??list.FirstOrDefault();
        if(net!=next){net=next;hint="";Invalidate();}
    }
    void Toggle(){
        if(pointer==null)return;
        pointer.Paused=!pointer.Paused;pointer.Return();
        pause.Text=pointer.Paused?"恢复穿屏":"暂停穿屏";
        tray.Text=pointer.Paused?"越界 · 已暂停":"越界 · 双击打开";Invalidate();
    }
    void Mode(bool direct){
        int side=hub.PairSide;
        if(hub.Code!=null)return;
        hint="";
        if(direct&&hub.HasDirect&&!hub.DirectPair){hint="热点主机已配对，其他设备请用普通连接";return;}
        if(direct&&AppRule.Hotspot(net?.IP)==null){hint="请先选择已连接手机热点的 WLAN 网卡";return;}
        hotspotMode=direct;
        if(side>=0){
            if(hub.Slots.All(s=>s.Identity==null))hub.Stop();
            Choose(side);
        }
        Invalidate();
    }
    void Choose(int index){
        pointer?.Return();hub.Cancel();selected=index;hint="";
        if(hub.Slots[index].Identity==null){
            try {
                if(net is not Network n){hint="请连接同一局域网，然后重新选择网卡。";return;}
                if(hotspotMode&&!hub.HasDirect){
                    var phone=AppRule.Hotspot(n.IP);
                    if(phone==null){hint="请先选择已连接手机热点的 WLAN 网卡";return;}
                    hub.BeginDirect(index,n.IP,phone);
                }else{
                    hotspotMode=false;
                    if(!hub.Listening)hub.Start(n.IP);
                    hub.Begin(index);
                }
            }catch(Exception ex){hint="无法监听此地址，请检查网卡或端口 42786。";System.Diagnostics.Debug.WriteLine(ex.Message);}
        }
        Invalidate();
    }
    void Stop(){
        pointer?.Return();hub.Stop();RefreshNet();Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);var pt=new Point((int)(e.X/ScaleFactor),(int)(e.Y/ScaleFactor));
        var region=areas.FirstOrDefault(r=>r.rect.Contains(pt)).rect;
        if(region!=areas.FirstOrDefault(r=>r.rect.Contains(hover)).rect){hover=pt;Invalidate();}
        hover=pt; Cursor=region.IsEmpty?Cursors.Default:Cursors.Hand;
    }
    protected override void OnMouseLeave(EventArgs e){hover=new Point(-1,-1);Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseClick(MouseEventArgs e){
        if(e.Button==MouseButtons.Left){
            var p=new Point((int)(e.X/ScaleFactor),(int)(e.Y/ScaleFactor));
            var handler=areas.FirstOrDefault(a=>a.rect.Contains(p)).callback;
            handler?.Invoke();Invalidate();
        }
        base.OnMouseClick(e);
    }
    static GraphicsPath Rounded(Rectangle b,int r){
        var g=new GraphicsPath();int d=2*r;
        g.AddArc(b.Left,b.Top,d,d,180,90);g.AddArc(b.Right-d,b.Top,d,d,270,90);
        g.AddArc(b.Right-d,b.Bottom-d,d,d,0,90);g.AddArc(b.Left,b.Bottom-d,d,d,90,90);g.CloseFigure();return g;
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.ScaleTransform(ScaleFactor,ScaleFactor);g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;areas.Clear();
        void Box(Rectangle b,Color fill,int radius=12,Color? stroke=null){
            using var path=Rounded(b,radius);using var brush=new SolidBrush(fill);g.FillPath(brush,path);
            if(stroke.HasValue){using var pen=new Pen(stroke.Value,1.3f);g.DrawPath(pen,path);}
        }
        void T(string s,int x,int y,int size=14,Color? c=null,bool bold=false,int width=600,bool center=false){
            using var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            using var b=new SolidBrush(c??ink);
            using var fmt=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
            g.DrawString(s,f,b,new RectangleF(x,y,width,size+13),fmt);
        }
        void Button(string s,int x,int y,int w,Action act,bool primary=false,int h=36){
            var r=new Rectangle(x,y,w,h);areas.Add((r,act));bool hot=r.Contains(hover);
            Box(r,primary?hot?ink:green:hot?soft:Hex("F0F5F2"),8);
            T(s,x,y+(h-27)/2,14,primary?Color.White:green,true,w,true);
        }
        g.DrawIcon(Icon!,new Rectangle(25,22,44,44));
        T("越界",78,20,24,ink,true,64);T("EdgeFlow",144,26,16,muted,true);
        T("局域网   /   0.3.0",234,27,14,muted);
        Button("连接助手",413,24,112,HelpConnect);
        Button(pointer?.Paused==true?"恢复穿屏":"暂停穿屏",538,24,105,Toggle);
        Button("收进托盘",656,24,138,()=>{hub.Cancel();Hide();},true);
        Box(new(24,87,400,447),Color.White,18,line);
        T("设备布局",46,101,18,ink,true);T("选择一个位置配对",238,104,13,muted,false,163);
        var adapter=new Rectangle(46,139,355,37);
        areas.Add((adapter,SelectAdapter));Box(adapter,adapter.Contains(hover)?soft:Hex("F2F7F4"),9,line);
        T(net?.ToString()??"未找到网络，点此重试",58,144,14,ink,true,288);
        T("切换",348,144,13,green,true,46,true);
        for(int i=0;i<3;i++){
            int k=i;var s=hub.Slots[i];
            Rectangle r=i switch{0=>new(42,305,96,132),2=>new(310,305,96,132),_=>new(150,192,148,85)};
            bool live=s.Link is {Ready:true,Closed:false},focus=selected==i&&(hub.PairSide>=0||s.Identity!=null);
            areas.Add((r,()=>Choose(k)));
            Box(r,live?soft:r.Contains(hover)||focus?Hex("EDF6F2"):Hex("F6F8F8"),14,focus||live?green:line);
            string arrow=i==0?"←":i==1?"↑":"→";
            int y=r.Y+(r.Height-72)/2;
            T(arrow+" "+s.Title,r.X,y,14,green,true,r.Width,true);
            T(s.Identity==null?"＋  配对":s.Name!,r.X+4,y+25,14,ink,true,r.Width-8,true);
            T(pointer?.Active==i?"控制中":live?"已就绪":s.Link?.Sleeping==true?"息屏待机":s.Link!=null?"已暂停":s.Identity!=null?"等待重连":"未连接",r.X,y+49,12,muted,false,r.Width,true);
        }
        Box(new(151,316,146,90),ink,10);T("这台电脑",151,336,17,Color.White,true,146,true);
        T("Windows",151,360,13,Hex("B7E6CE"),false,146,true);
        Box(new(192,411,64,5),muted,2);
        bool direct=hub.DirectPair||hotspotMode&&!hub.HasDirect;
        Button("普通连接",46,451,154,()=>Mode(false),!direct);
        Button("手机热点直连",210,451,191,()=>Mode(true),direct);
        T(direct?"电脑主动连接开热点的手机，点空位扫码":"底部保留给任务栏与系统托盘",38,494,13,muted,false,372,true);
        Box(new(440,87,356,447),Color.White,18,line);
        if(hub.PairSide>=0){
            int s=hub.PairSide;
            T("配对 · "+hub.Slots[s].Title,462,102,18,ink,true);
            T($"剩余 {Math.Max(0,(hub.PairUntil-Environment.TickCount64+999)/1000)} 秒",670,105,13,muted,false,106,true);
            if(hub.Code==null){
                int area=(int)(216*ScaleFactor);
                if(cached!=hub.QrData||area!=qrArea){
                    qrArea=area;
                    qr?.Dispose();cached=hub.QrData;
                    using var gen=new QRCodeGenerator();using var code=gen.CreateQrCode(cached,QRCodeGenerator.ECCLevel.M);
                    using var png=new PngByteQRCode(code);using var mem=new MemoryStream(png.GetGraphic(Math.Max(1,area/code.ModuleMatrix.Count)));
                    using var temp=new Bitmap(mem);qr=new Bitmap(temp);
                }
                T("打开安卓端「扫码配对」",450,137,14,muted,false,336,true);
                var state=g.Save();g.ResetTransform();
                g.DrawImageUnscaled(qr!,(int)(618*ScaleFactor)-qr!.Width/2,(int)(271*ScaleFactor)-qr.Height/2);
                g.Restore(state);
                T((hub.DirectPair?"热点直连   ":"手动连接   ")+hub.Address,450,380,14,ink,true,336,true);
                T("指纹   "+hub.Fingerprint[..16],450,408,14,muted,false,336,true);
                T(hub.DirectPair?"请用开热点的手机扫码":"只与自己的设备配对",450,441,13,muted,false,336,true);
                Button("取消配对",468,478,300,()=>{hub.Cancel();if(hub.Slots.All(a=>a.Identity==null))Stop();});
            }else{
                T(hub.PendingName!,460,201,20,ink,true,316,true);
                T("核对手机上显示的校验码",460,247,15,muted,false,316,true);
                T(hub.Code,452,294,41,green,true,332,true);
                T("一致且由你发起时，才允许连接",450,369,14,muted,false,336,true);
                Button("拒绝",467,458,116,()=>hub.Confirm(false));Button("确认连接",595,458,174,()=>hub.Confirm(true),true);
            }
        }else if(hub.Slots[selected].Identity!=null){
            var s=hub.Slots[selected];
            T(s.Title+"  /  "+s.Name,462,106,18,ink,true,310);
            void Adjust(string label,int y,string val,Action minus,Action plus){
                T(label,462,y,14);Button("−",580,y-4,40,minus);
                T(val,618,y,14,ink,true,76,true);Button("＋",695,y-4,40,plus);
            }
            Adjust("移动速度",174,s.Speed+"%",()=>s.Speed=Math.Max(30,s.Speed-10),()=>s.Speed=Math.Min(250,s.Speed+10));
            Adjust("入口起点",229,s.Start+"%",()=>s.Start=Math.Max(0,s.Start-5),()=>s.Start=Math.Min(s.End-15,s.Start+5));
            Adjust("入口终点",284,s.End+"%",()=>s.End=Math.Max(s.Start+15,s.End-5),()=>s.End=Math.Min(100,s.End+5));
            T("从左到右或从上到下计算入口位置",462,325,13,muted);
            T(s.Link is {Rtt:>=0} peer?$"往返 {peer.Rtt} ms   ·   近一秒发送 {peer.Frequency} 次移动":"锁屏或断线时自动收回光标",462,352,13,muted);
            Button("断开并解除配对",464,428,308,()=>hub.Revoke(selected));
            Button("停止全部连接",464,475,308,Stop);
        }else{
            T("从这里开始",464,106,19,ink,true);
            string[] title=[direct?"已选择手机热点直连":"连接同一个局域网","选择左侧、上方或右侧","用安卓端扫码并确认"];
            string[] sub=[direct?"电脑连上手机热点，保持防火墙开启。":"手机开热点时，可点左下方热点直连。","点选空位，生成两分钟有效的二维码。","核对校验码，再把鼠标推出对应边缘。"];
            for(int j=0;j<3;j++){
                int y=169+j*80;Box(new(464,y,30,30),soft,14);T((j+1).ToString(),464,y+1,14,green,true,30,true);
                T(title[j],504,y,15,ink,true,266);T(sub[j],504,y+29,13,muted,false,272);
            }
            T("鼠标移向手机靠电脑的边缘，即可回到电脑。",461,423,14,muted,false,317);
            Button(hub.Address==null?"配对第一台设备":"停止全部连接",464,476,307,()=>{if(hub.Address==null)Choose(0);else Stop();},true);
        }
        string status=hint!=""?hint:pointer?.Available==false?"输入初始化失败，请检查快捷键":pointer?.Paused==true?"已暂停":pointer?.Guarded==true?"全屏、锁屏或多显示器，穿屏已暂停":pointer?.Active>=0?"正在控制"+hub.Slots[pointer.Active].Title:net==null?"未发现局域网网卡":hub.Address==null?"未连接":"等待穿屏  ·  "+hub.Slots.Count(x=>x.Link?.Ready==true)+" 台就绪";
        T(status,30,552,14,green,true,380);
        T("立即回电脑    "+(pointer?.Hotkey??"Ctrl + Alt + F12"),475,552,14,muted,false,316,true);
    }
}
