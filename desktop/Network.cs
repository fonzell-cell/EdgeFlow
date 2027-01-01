using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;

namespace EdgeFlow;

internal sealed class Slot(string title) {
    public readonly string Title=title;
    public string? Identity, Name;
    public Peer? Link;
    public int Speed=100, Start=0, End=100;
    public void Forget() {
        Identity=Name=null;
        var old=Link; Link=null; old?.Dispose();
    }
}

// Pending movement is replaceable. Buttons and session boundaries are always ordered.
internal sealed class Delivery(string value) {
    string? payload=value;
    public bool Replace(string next){
        var p=Volatile.Read(ref payload);
        return p!=null&&Interlocked.CompareExchange(ref payload,next,p)==p;
    }
    public string Take()=>Interlocked.Exchange(ref payload,null)!;
}
internal sealed class Peer(TcpClient client, SslStream stream) : IDisposable {
    // Outbox is bounded. A stalled transport releases control rather than replaying a backlog.
    readonly Channel<Delivery> queue=Channel.CreateBounded<Delivery>(new BoundedChannelOptions(48){
        SingleReader=true,SingleWriter=false,AllowSynchronousContinuations=false});
    Delivery? move;
    int sent;
    long started=Environment.TickCount64, ping;
    public int Rtt=-1,Frequency;
    public void Pong(long now){
        if(ping>0){Rtt=(int)Math.Max(0,now-ping);ping=0;}
        if(now-started>=1000){
            Frequency=(int)Math.Round(1000.0*Interlocked.Exchange(ref sent,0)/(now-started));started=now;
        }
    }
    public int W,H;
    public long Last=Environment.TickCount64;
    public bool Ready;
    public volatile bool Sleeping;
    public int Slop,Hold;
    public void SetSleep(bool sleep){
        Sleeping=sleep;Ready=false;Last=Environment.TickCount64;ping=0;Rtt=-1;
    }
    public volatile bool Closed;
    public void Send(string line) {
        if(Closed)return;
        if(line=="PING"){
            if(ping!=0)return;
            ping=Environment.TickCount64;
        }
        bool motion=line.StartsWith("M ",StringComparison.Ordinal);
        if(motion&&move!=null&&move.Replace(line))return;
        var item=new Delivery(line);move=motion?item:null;
        if(!queue.Writer.TryWrite(item))Dispose();
    }
    public async Task Writer() {
        try {
            await foreach(var item in queue.Reader.ReadAllAsync()){
                var line=item.Take();
                await stream.WriteAsync(Encoding.ASCII.GetBytes(line+"\n"));
                if(line.StartsWith("M ",StringComparison.Ordinal))Interlocked.Increment(ref sent);
            }
        } catch(Exception e) when(e is IOException or ObjectDisposedException or SocketException or AuthenticationException) {}
        finally { Dispose(); }
    }
    public void Dispose() {
        if(Closed)return;
        Closed=true; queue.Writer.TryComplete();client.Dispose();
    }
}

internal sealed class Hub : IDisposable {
    public const int Port=42786;
    public static bool Local(IPAddress ip) {
        var a=ip.GetAddressBytes();
        return a.Length==4 && (a[0]==10 || a[0]==192&&a[1]==168 || a[0]==172&&a[1]>=16&&a[1]<=31 || IPAddress.IsLoopback(ip));
    }
    public readonly Slot[] Slots=[new("左侧"),new("上方"),new("右侧")];
    readonly X509Certificate2 certificate;
    readonly SemaphoreSlim capacity=new(7);
    readonly SynchronizationContext ui;
    public string Fingerprint=>certificate.GetCertHashString(HashAlgorithmName.SHA256);
    public string? Ticket {get;private set;}
    public int PairSide=-1;
    public long PairUntil;
    public string? Code, PendingName;
    TaskCompletionSource<bool>? request;
    public Action Changed=()=>{};
    public Action<int,string[]> Message=delegate{};
    public Action<int> Lost=delegate{};
    TcpListener? listener;
    sealed record Route(IPAddress Pc,IPAddress Mobile,int Index);
    Route? direct;
    public bool Listening=>listener!=null;
    public bool HasDirect=>direct!=null;
    public bool DirectPair=>direct!=null&&direct.Index==PairSide;
    public IPAddress? Address=> (listener?.LocalEndpoint as IPEndPoint)?.Address??direct?.Pc;
    public string QrData=>$"EF1|{Address}|{Fingerprint}|{Ticket}"+(DirectPair?"@"+direct!.Mobile:"");
    bool Current(object source)=>ReferenceEquals(listener,source)||ReferenceEquals(direct,source);
    public void BeginDirect(int side,IPAddress pc,IPAddress mobile){
        if(direct!=null||Slots[side].Identity!=null||!Local(pc)||!Local(mobile)||(Address!=null&&!Address.Equals(pc)))throw new InvalidOperationException();
        Cancel();
        var route=direct=new Route(pc,mobile,side);
        Invite(side);_=Dial(route);
    }
    // Outbound TCP to the explicitly selected hotspot host only. TLS identity and pairing stay unchanged.
    async Task Dial(Route route){
        int tries=0;
        while(ReferenceEquals(direct,route)){
            if(Slots[route.Index].Identity==null&&Environment.TickCount64>=PairUntil)return;
            try{
                using var tcp=new TcpClient(new IPEndPoint(route.Pc,0));
                using var timeout=new CancellationTokenSource(1350);
                await tcp.ConnectAsync(route.Mobile,Port+1,timeout.Token);
                if(!ReferenceEquals(direct,route))return;
                if(capacity.Wait(0)){
                    tries=0;
                    await Task.Run(()=>Serve(route,tcp));
                }
            }catch(Exception ex) when(ex is SocketException or OperationCanceledException or IOException or ObjectDisposedException){}
            if(!ReferenceEquals(direct,route))return;
            int delay=Slots[route.Index].Identity==null?900:Math.Min(10000,1000*(1+tries++));
            await Task.Delay(delay);
        }
    }
    public Hub(SynchronizationContext ctx) {
        ui=ctx;
        using var key=RSA.Create(2048);
        var req=new CertificateRequest("CN=EdgeFlow LAN",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        using var temp=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(90));
        certificate=new X509Certificate2(temp.Export(X509ContentType.Pfx));
    }
    public void Start(IPAddress ip) {
        if(listener!=null || !Local(ip))throw new InvalidOperationException("请选择局域网地址。");
        var l=new TcpListener(ip,Port);
        l.Server.ExclusiveAddressUse=true;
        l.Start(8);listener=l;_=Accept(l);
    }
    public void Begin(int side) {
        if(listener==null||Slots[side].Identity!=null)return;
        Cancel(); Invite(side);
    }
    void Invite(int side){
        PairSide=side; Ticket=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        PairUntil=Environment.TickCount64+120000;
        Changed();
    }
    public void Confirm(bool yes)=>request?.TrySetResult(yes);
    public void Cancel() {
        if(DirectPair&&Slots[PairSide].Identity==null)direct=null;
        Confirm(false);request=null;Code=PendingName=Ticket=null;PairSide=-1;PairUntil=0;
    }
    public void Revoke(int index) {
        if(direct?.Index==index)direct=null;
        Lost(index);Slots[index].Forget();Changed();
    }
    public void Stop() {
        direct=null;var l=listener;listener=null;l?.Stop();Cancel();
        for(int i=0;i<3;i++){Lost(i);Slots[i].Forget();}
        Changed();
    }
    public void Dispose(){Stop();certificate.Dispose();}
    async Task Accept(TcpListener source) {
        try {
            while(source==listener) {
                var c=await source.AcceptTcpClientAsync().ConfigureAwait(false);
                if(c.Client.RemoteEndPoint is not IPEndPoint remote || !Local(remote.Address) || !capacity.Wait(0)){
                    c.Dispose();continue;
                }
                _=Task.Run(()=>Serve(source,c));
            }
        } catch(Exception ex) when(ex is SocketException or ObjectDisposedException or InvalidOperationException) {
            ui.Post(_=>{if(listener==source)Stop();},null);
        }
    }
    Task<T> OnUI<T>(Func<Task<T>> run) {
        var answer=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(async _=>{try{answer.TrySetResult(await run());}catch(Exception ex){answer.TrySetException(ex);}},null);
        return answer.Task;
    }
    async Task<int> Join(object source,Peer p,string[] parts) {
        if(!Current(source)||parts.Length!=5||parts[0]!="EF1"||parts[2].Length!=64)return -1;
        var id=Convert.ToHexString(SHA256.HashData(Convert.FromHexString(parts[2])));
        int side=Array.FindIndex(Slots,x=>x.Identity==id);
        if((source is Route)!=(side==-1?DirectPair:direct?.Index==side))return -1;
        if(side==-1) {
            if(PairSide<0||request!=null||Environment.TickCount64>=PairUntil||
               (parts[1]!=Ticket && (DirectPair||parts[1]!="manual")))return -1;
            var name=Encoding.UTF8.GetString(Convert.FromBase64String(parts[3]));
            name=new string(name.Where(ch=>char.IsLetterOrDigit(ch)||" -_.".Contains(ch)).Take(30).ToArray()).Trim();
            if(name.Length==0)name="Android";
            if(parts[4]!="pair")return -1;
            side=PairSide;
            var gate=request=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Code=id[..6];PendingName=name;
            p.Send($"WAIT {side} {Code}");Changed();
            var confirmed=await Task.WhenAny(gate.Task,Task.Delay(45000))==gate.Task && await gate.Task;
            if(request!=gate||!Current(source))return -1;
            request=null;Code=PendingName=null;
            if(!confirmed||Environment.TickCount64>=PairUntil||p.Closed){Changed();return -1;}
            Slots[side].Identity=id;Slots[side].Name=name;Cancel();
        }
        var slot=Slots[side];
        if(slot.Link!=null){Lost(side);slot.Link.Dispose();}
        slot.Link=p;p.Last=Environment.TickCount64;
        p.Send($"OK {side}");Changed();
        return side;
    }
    async Task Serve(object source,TcpClient c) {
        int side=-1; Peer? peer=null;
        try {
            using var client=c;client.NoDelay=true;
            using var tls=new SslStream(client.GetStream(),false);
            using var cts=new CancellationTokenSource(6000);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
                ServerCertificate=certificate,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13
            },cts.Token);
            using var reader=new StreamReader(tls,Encoding.ASCII,false,1024,true);
            char[] buf=new char[512];
            async Task<string[]> Read(int timeout) {
                int offset=0;
                using var timer=new CancellationTokenSource(timeout);
                while(offset<buf.Length){
                    int n=await reader.ReadAsync(buf.AsMemory(offset,1),timer.Token);
                    if(n==0)throw new EndOfStreamException();
                    if(buf[offset]=='\n')return new string(buf,0,offset).TrimEnd('\r').Split(' ');
                    offset++;
                }
                throw new InvalidDataException();
            }
            var parts=await Read(5000);
            peer=new Peer(c,tls);
            _=peer.Writer();
            side=await OnUI(()=>Join(source,peer,parts));
            if(side<0)return;
            int rate=0;long epoch=Environment.TickCount64;
            while(!peer.Closed){
                var msg=await Read(peer.Sleeping?120000:4500);
                if(msg[0]=="SLEEP")peer.Sleeping=true;
                long now=Environment.TickCount64;
                if(now-epoch>=1000){epoch=now;rate=0;}
                if(++rate>90)break;
                ui.Post(_=>{
                    if(!Current(source)||Slots[side].Link!=peer)return;
                    if(msg[0]=="STOP"){Revoke(side);return;}
                    if(peer.Closed)return;
                    peer.Last=now;
                    if(msg[0]=="SLEEP"){
                        Lost(side);peer.SetSleep(true);peer.Send("REST");Changed();return;
                    }
                    if(msg[0]=="WAKE"){
                        Lost(side);peer.SetSleep(false);peer.Send("PING");Changed();return;
                    }
                    if(msg[0]=="PONG"){peer.Pong(now);return;}
                    Message(side,msg);
                },null);
            }
        }catch(Exception ex) when(ex is IOException or SocketException or AuthenticationException or
            OperationCanceledException or ObjectDisposedException or FormatException or InvalidDataException or InvalidOperationException or ArgumentException){}
        finally {
            peer?.Dispose();capacity.Release();
            if(side>=0 && peer!=null)ui.Post(_=>{
                if(Slots[side].Link==peer){Lost(side);Slots[side].Link=null;Changed();}
            },null);
        }
    }
}
