using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;

namespace EdgeFlow;

// Only this small helper runs elevated, with no mouse capture and no sockets.
internal static class AppRule {
    static dynamic Com(string id)=>Activator.CreateInstance(Type.GetTypeFromProgID(id,true)!)!;
    public static bool Usable(string s,out IPAddress address){
        address=IPAddress.None;
        if(!IPAddress.TryParse(s,out var ip)||ip.ToString()!=s||!Hub.Local(ip)||IPAddress.IsLoopback(ip))return false;
        address=ip;return true;
    }
    public static bool SameSubnet(IPAddress pc,IPAddress phone,IPAddress mask){
        if(pc.Equals(phone)||!Usable(pc.ToString(),out _)||!Usable(phone.ToString(),out _))return false;
        byte[] a=pc.GetAddressBytes(),b=phone.GetAddressBytes(),m=mask.GetAddressBytes();
        if(m.Length!=4||m[0]!=255)return false;
        bool network=true,broadcast=true;
        for(int i=0;i<4;i++){
            if((a[i]&m[i])!=(b[i]&m[i]))return false;
            if((b[i]&~m[i])!=0)network=false;
            if((b[i]|m[i])!=255)broadcast=false;
        }
        return !network&&!broadcast;
    }
    public static bool Valid(IPAddress pc,IPAddress phone){
        return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Any(u=>u.Address.Equals(pc)&&SameSubnet(pc,phone,u.IPv4Mask));
    }
    public static IPAddress? Hotspot(IPAddress? ip){
        if(ip==null)return null;
        try{
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                if(n.OperationalStatus!=OperationalStatus.Up||n.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211)continue;
                var props=n.GetIPProperties();
                var u=props.UnicastAddresses.FirstOrDefault(a=>a.Address.Equals(ip));
                if(u!=null)return props.GatewayAddresses.Select(g=>g.Address).FirstOrDefault(g=>SameSubnet(ip,g,u.IPv4Mask));
            }
        }catch(NetworkInformationException){}
        return null;
    }
    static string Prefix=>"EdgeFlow-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Application.ExecutablePath.ToUpperInvariant())))[..12]+"-";
    internal static dynamic Build(string local,string remote,int profiles){
        if(profiles<=0||(profiles&~6)!=0||!Usable(local,out _)||!Usable(remote,out _))throw new ArgumentException();
        dynamic rule=Com("HNetCfg.FWRule");
        rule.Name=Prefix+local+"-"+remote;rule.Description="越界鼠标 · 指定手机到本机 TCP 42786";
        rule.ApplicationName=Application.ExecutablePath;rule.Direction=1;rule.Protocol=6;rule.LocalPorts=Hub.Port.ToString();
        rule.LocalAddresses=local;rule.RemoteAddresses=remote;rule.Profiles=profiles;
        rule.EdgeTraversal=false;rule.Action=1;rule.Enabled=true;
        return rule;
    }
    public static int Run(string[] args){
        try{
            bool remove=args.Length==2&&args[1]=="clear";
            if(!remove&&(args.Length!=4||args[1]!="allow"||!Usable(args[2],out var pc)||!Usable(args[3],out var mobile)||!Valid(pc,mobile)))return 2;
            string path=Application.ExecutablePath;
            dynamic policy=Com("HNetCfg.FwPolicy2");
            dynamic rules=policy.Rules;
            string prompt=remove?"撤销本路径下越界鼠标创建的全部定向放行规则？":
                $"只允许手机 {args[3]} 访问这台电脑的 {args[2]}，TCP {Hub.Port}。\n规则持续有效，网络更换前请撤销。仅在可信网络使用。";
            if(MessageBox.Show(prompt+"\n\n"+path,"越界鼠标 · 防火墙确认",MessageBoxButtons.YesNo,
               MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 3;
            if(remove){
                var names=new List<string>();
                foreach(dynamic r in rules){
                    if(((string)r.Name).StartsWith(Prefix,StringComparison.Ordinal)&&
                       string.Equals((string?)r.ApplicationName,path,StringComparison.OrdinalIgnoreCase)
                       &&(int)r.Direction==1&&(int)r.Protocol==6&&(string?)r.LocalPorts==Hub.Port.ToString()
                       &&(int)r.Action==1)names.Add((string)r.Name);
                }
                foreach(var n in names.Distinct())rules.Remove(n);
            }else{
                int profiles=(int)policy.CurrentProfileTypes&6;
                if(profiles==0)return 4;
                dynamic rule=Build(args[2],args[3],profiles);
                rules.Add(rule);
            }
            return 0;
        }catch(Exception){return 5;}
    }
}
internal sealed class ConnectionHelp:Form{
    readonly IPAddress? address;
    readonly TextBox mobile=new();
    readonly Label status=new();
    public ConnectionHelp(IPAddress? ip,bool listening){
        address=ip;
        Text="越界鼠标   /   连接助手";StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=MaximizeBox=false;
        BackColor=Color.FromArgb(245,250,247);ForeColor=Color.FromArgb(21,61,53);
        Font=new Font("Microsoft YaHei UI",10);AutoScaleMode=AutoScaleMode.None;
        float scale=Math.Min(DeviceDpi/96f,Math.Min((Screen.PrimaryScreen!.WorkingArea.Height-70)/504f,(Screen.PrimaryScreen.WorkingArea.Width-30)/538f));
        int S(int x)=>(int)(x*scale);
        ClientSize=new(S(538),S(504));
        void Add(Control c,int x,int y,int w,int h,int size=14,bool bold=false){
            c.Bounds=new(S(x),S(y),S(w),S(h));c.Font=new Font("Microsoft YaHei UI",size*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            Controls.Add(c);
        }
        void TextAt(string text,int top,int h,int size=14,bool bold=false)=>Add(new Label{Text=text},24,top,490,h,size,bold);
        Button Btn(string title,int x,int y,int w,Action click,bool primary=false){
            var button=new Button{Text=title,FlatStyle=FlatStyle.Flat,BackColor=primary?Color.FromArgb(20,106,86):Color.White,
                ForeColor=primary?Color.White:ForeColor,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;button.Click+=(_,_)=>click();Add(button,x,y,w,38);
            return button;
        }
        TextAt("先核对网络，再检查防火墙",20,36,21,true);
        TextAt(ip==null?"未找到局域网地址":(listening?"正在监听   ":"当前选择   ")+ip+"   ·   TCP 42786"+(listening?"":"   ·   点击布局空位开始监听"),63,29,14,true);
        TextAt("手机开热点时，优先点主窗口「手机热点直连」，再点空位扫码。\n电脑开热点，手机连它，选热点网卡地址，常见为 192.168.137.1。\n同一路由器下，选择电脑的 Wi-Fi 或以太网。换网卡后重新扫码。",98,79);
        Btn("电脑移动热点",24,183,148,()=>Open("ms-settings:network-mobilehotspot"));
        Btn("防火墙设置",180,183,136,()=>Open(Path.Combine(Environment.SystemDirectory,"control.exe"),"/name Microsoft.WindowsFirewall"));
        Btn("防火墙允许的应用",324,183,190,()=>Open(Path.Combine(Environment.SystemDirectory,"control.exe"),"/name Microsoft.WindowsFirewall /page pageConfigureApps"));
        TextAt("普通连接 · 定向放行",246,31,17,true);
        Btn("手机开热点 · 填入网关",285,237,229,()=>{
            var gateway=AppRule.Hotspot(address);
            mobile.Text=gateway?.ToString()??"";
            status.Text=gateway==null?"找不到无线网关，请选电脑连接手机热点的 WLAN 地址，或手动填写手机 IPv4。":
                "已填入 WLAN 网关 "+gateway+"。仅在电脑直连自己手机的热点时使用。请核对后点「定向放行」，切换网络前可撤销。";
        });
        TextAt("填安卓端「连接助手」中的手机 IPv4。仅放行当前程序、这对地址\n和 TCP 42786，需管理员授权。请只在可信网络使用。",282,56);
        mobile.PlaceholderText="手机 IPv4 地址";Add(mobile,24,348,203,38,16);
        Btn("定向放行",236,343,127,()=>Change(false),true).Enabled=ip!=null;
        Btn("撤销本版放行",371,343,143,()=>Change(true));
        status.Text="规则会保留，切换网络前可在这里撤销。不会关闭系统防火墙。\n若仍不通，请检查两端是否允许局域网互访，或换用个人热点。";
        Add(status,24,402,490,92);
    }
    void Open(string path,string args=""){
        try{Process.Start(new ProcessStartInfo(path,args){UseShellExecute=true});}
        catch{status.Text="无法打开系统设置，请从开始菜单搜索「防火墙和网络保护」或「移动热点」。";}
    }
    async void Change(bool clear){
        try{
            string ip=mobile.Text.Trim();
            if(!clear&&(address==null||!AppRule.Usable(ip,out var phone)||!AppRule.Valid(address,phone))){
                status.Text="请填写与电脑处于同一网段的手机 IPv4 地址。手机开热点时，填写手机热点对应的本机地址。";return;
            }
            var start=new ProcessStartInfo(Application.ExecutablePath){UseShellExecute=true,Verb="runas"};
            start.ArgumentList.Add("--firewall");start.ArgumentList.Add(clear?"clear":"allow");
            if(!clear){start.ArgumentList.Add(address!.ToString());start.ArgumentList.Add(ip);}
            Enabled=false;
            using var process=Process.Start(start)!;await process.WaitForExitAsync();
            status.Text=process.ExitCode switch {
                0=>clear?"已撤销当前路径下本应用创建的定向规则。":"已写入定向规则。请重新扫码。其他阻止规则和路由器隔离仍可能影响连接。",
                3=>"已取消。",2=>"地址已变化，请重新选择网卡。",_=>"未能更新规则。可打开「防火墙允许的应用」检查，或联系管理员。"};
        }catch{status.Text="未完成授权或系统阻止操作。可以使用上方的系统设置入口。";}
        finally{if(!IsDisposed)Enabled=true;}
    }
}
