using System.Net;
using System.Diagnostics;
using QRCoder;
using EdgeFlow;
ApplicationConfiguration.Initialize();
using var form=new Form{ShowInTaskbar=false,Opacity=0};
form.Shown+=async (_,_)=>{
    try {
        using var hub=new Hub(SynchronizationContext.Current!);
        void RenderCode(){
        using var generator=new QRCodeGenerator();
        using var data=generator.CreateQrCode(hub.QrData,QRCodeGenerator.ECCLevel.M);
        using var png=new PngByteQRCode(data);
        using var stream=new MemoryStream(png.GetGraphic(216/data.ModuleMatrix.Count));
        using var image=new Bitmap(stream);
        image.Save("obj/test-code.png",System.Drawing.Imaging.ImageFormat.Png);
        }
        int approved=0,connections=0,replies=0,rests=0;
        hub.Changed=()=>{if(hub.Slots[2].Link is {Sleeping:true,Ready:false})rests++;if(hub.Code!=null&&hub.PendingName=="TestPhone"&&hub.PairSide==2){approved++;hub.Confirm(true);}};
        hub.Message=(i,m)=>{
            var peer=hub.Slots[i].Link!;
            if(m[0]=="CAP"){peer.Slop=int.Parse(m[1]);peer.Hold=int.Parse(m[2]);}
            if(m[0]=="SIZE"){
                if(peer.Slop!=20||peer.Hold!=500)throw new Exception("capability missing");
                if(peer.Sleeping)throw new InvalidOperationException("Sleep did not clear");
                peer.W=int.Parse(m[1]);peer.H=int.Parse(m[2]);peer.Ready=peer.W>0&&peer.H>0;
                if(!peer.Ready)throw new InvalidDataException("Invalid size");
                connections++;
                peer.Send("PING");
                peer.Send($"E {connections} 9 123");
            }else if(m[0]=="A"){
                if(int.Parse(m[1])!=connections)throw new InvalidOperationException();
                replies++;
                if(connections==2){
                    peer.Send("D 2 10 90 0");
                    for(int x=11;x<=5010;x++)peer.Send($"M 2 {x} 90 0");
                    peer.Send("U 2 5010 90 0");
                    peer.Send("B 2 5010 90 0");
                }
                peer.Send($"M {connections} 55 176 0");
            }
        };
        foreach(string mode in new[]{"QR","manual","hotspot"}){
            approved=connections=replies=rests=0;
            if(mode=="hotspot"){
                hub.Stop();hub.BeginDirect(2,IPAddress.Loopback,IPAddress.Loopback);
                if(hub.Listening||!hub.DirectPair)throw new InvalidOperationException("unexpected desktop listener");
            }else{
                if(!hub.Listening)hub.Start(IPAddress.Loopback);
                hub.Begin(2);
            }
            RenderCode();
            var info=new ProcessStartInfo(args[0]){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            foreach(string arg in new[]{"-cp","obj/testclasses;vendor/zxing-core-3.5.3.jar","TestPhone",mode})info.ArgumentList.Add(arg);
            using var java=Process.Start(info)!;
            await java.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(22));
            if(java.ExitCode!=0)Console.Error.WriteLine(await java.StandardError.ReadToEndAsync());
            await Task.Delay(350);
            if(java.ExitCode!=0||rests<2||approved!=1||connections!=2||replies!=2||hub.Slots[2].Identity!=null)
                throw new Exception($"failed {mode} rests={rests} java={java.ExitCode} approvals={approved} sessions={connections} acknowledgements={replies} revoked={hub.Slots[2].Identity==null}");
            Console.WriteLine($"PASS {mode}, sleep, wake, network loss during sleep and rejoin, TLS, invalid pin rejected, one approval, Java Link restart, 5000-move burst, final coordinate and D/U/B order, phone revocation.");
        }
    } catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
    finally{form.Close();}
};Application.Run(form);
