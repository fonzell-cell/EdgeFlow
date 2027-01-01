using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;

namespace EdgeFlow;
internal static class Checks {
    static void Require(bool b,string s){if(!b)throw new Exception(s);}
    public static void Run(){
        var path=Path.Combine(AppContext.BaseDirectory,"checks.txt");
        using var f=new Form{ShowInTaskbar=false,Opacity=0};
        f.Shown+=async (_,_)=>{
            try{
                var press=new LeftPress();
                press.Start(100,100,0,false);
                Require(!press.Commit(106,107,499,20,500),"tablet jitter");
                Require(press.Commit(100,100,500,20,500)&&!press.Commit(100,100,600,20,500),"hold once");
                press.Start(100,100,1000,false);
                Require(press.Commit(122,100,1010,20,500),"immediate drag");
                var local=IPAddress.Parse("192.168.43.11");var mask=IPAddress.Parse("255.255.255.0");
                Require(AppRule.SameSubnet(local,IPAddress.Parse("192.168.43.1"),mask),"hotspot gateway");
                foreach(string bad in new[]{"192.168.43.11","192.168.43.255","192.168.43.0","127.0.0.1","192.168.44.1","8.8.8.8"})
                    Require(!AppRule.SameSubnet(local,IPAddress.Parse(bad),mask),"unexpected firewall target "+bad);
                dynamic rule=AppRule.Build("192.168.43.11","192.168.43.1",4);
                Require((int)rule.Protocol==6&&(int)rule.Direction==1&&(int)rule.Profiles==4&&
                    (string)rule.LocalPorts=="42786"&&((string)rule.RemoteAddresses).StartsWith("192.168.43.1/")&&
                    ((string)rule.LocalAddresses).StartsWith("192.168.43.11/")&&(string)rule.ApplicationName==Application.ExecutablePath,"rule scope");
                var delivery=new Delivery("M 1 1 1 0");
                Require(delivery.Replace("M 1 2 2 0")&&delivery.Take()=="M 1 2 2 0"&&!delivery.Replace("M 1 3 3 0"),"movement coalescing");
                foreach(var net in Network.All()){
                    if(AppRule.Hotspot(net.IP) is IPAddress gateway)Require(AppRule.Valid(net.IP,gateway),"wireless gateway");
                }
                using var h=new Hub(SynchronizationContext.Current!);
                h.Start(IPAddress.Loopback);
                var peers=new List<SslStream>();var readers=new List<StreamReader>();
                h.Changed=()=>{if(h.Code!=null)h.Confirm(true);};
                for(int side=0;side<3;side++){
                    h.Begin(side);
                    var tcp=new TcpClient();await tcp.ConnectAsync(IPAddress.Loopback,Hub.Port);
                    var tls=new SslStream(tcp.GetStream(),false,(_,cert,_,_)=>cert!.GetCertHashString(HashAlgorithmName.SHA256)==h.Fingerprint);
                    await tls.AuthenticateAsClientAsync("EdgeFlow");
                    string key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    await tls.WriteAsync(Encoding.ASCII.GetBytes($"EF1 {h.Ticket} {key} VGVzdA== pair\n"));
                    var rd=new StreamReader(tls);
                    Require((await rd.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)))!.StartsWith("WAIT "+side),"approval");
                    Require(await rd.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4))=="OK "+side,"connection");
                    peers.Add(tls);readers.Add(rd);
                }
                Require(h.Slots.All(s=>s.Link!=null),"concurrency");
                for(int k=0;k<3;k++){
                    h.Slots[k].Link!.Send("E "+k);
                    Require(await readers[k].ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(2))=="E "+k,"routing");
                    foreach(var (w,height) in new[]{(720,1280),(1080,2400),(2400,1080),(1440,3200),(2560,1600),(1600,2560),(2208,1840),(3840,2160)})
                    for(int j=0;j<=100;j++){
                        var m=new Motion();m.Enter(k,j/100d,w,height);
                        int x=k==0?20:k==2?-20:0,y=k==1?20:0;
                        Require(!m.Move(-x,-y,false),"moving toward device center");
                        Require(!m.Move(x,y,false),"move to initial position");
                        Require(!m.Move(x,y,true),"drag");Require(m.Move(x,y,false),"return");
                        Require(Math.Abs(m.Along-j/100d)<.001,"coordinate");
                        m.Enter(k,j/100d,w,height);
                        Require(m.Move(x,y,false),"direct return");
                        m.Enter(k,j/100d,w,height);
                        Require(!m.Move(-x*500,-y*500,false),"outside edge must clamp");
                        Require(m.X>=0&&m.Y>=0&&m.X<w&&m.Y<height,"bounds");
                    }
                }
                h.Revoke(1);Require(h.Slots[1].Link==null&&h.Slots[0].Link!=null&&h.Slots[2].Link!=null,"isolation");
                foreach(var p in peers)p.Dispose();
                File.WriteAllText(path,"PASS: disconnected firewall rule object (not applied), IP filtering, motion queue, TLS pinning, 3 simultaneous clients, approval flow, routing, revoke isolation, 2424 boundary cases, drag lock and clamping.");
            }catch(Exception e){File.WriteAllText(path,e.ToString());Environment.ExitCode=1;}
            finally{f.Close();}
        };Application.Run(f);
    }
}
