import cn.edgeflow.pointer.Link;
import com.google.zxing.*;
import com.google.zxing.qrcode.QRCodeReader;
import com.google.zxing.common.HybridBinarizer;
import java.util.concurrent.*;
import java.io.File;
import javax.imageio.ImageIO;
class TestPhone implements Link.Events {
    private final CountDownLatch done=new CountDownLatch(1);
    private final CountDownLatch standby=new CountDownLatch(1);
    private int paired=0,acks=0,moves=0,code=0;
    private int stage,last;
    public void message(Link link,String[] m){
        switch(m[0]){
            case "WAIT":if(m[2].equals(link.code))code++;break;
            case "OK":if(!m[1].equals("2"))throw new RuntimeException();
                link.send("CAP 20 500");
                if(++paired==1){
                    link.sleeping(true);link.send("SLEEP");
                    new Thread(()->{
                        try{Thread.sleep(3600);}catch(InterruptedException e){throw new RuntimeException(e);}
                        link.sleeping(false);link.send("WAKE");link.send("SIZE 1080 2400");
                    }).start();
                }else link.send("SIZE 1080 2400");
                break;
            case "PING":link.send("PONG");break;
            case "E":acks++;link.send("A "+m[1]);break;
            case "D":if(stage!=0)throw new AssertionError();stage=1;break;
            case "U":if(stage!=1||last!=5010)throw new AssertionError();stage=2;break;
            case "B":if(stage!=2)throw new AssertionError();stage=3;break;
            case "M":
                if(m[3].equals("90")){
                    int x=Integer.parseInt(m[2]);
                    if(stage!=1||x<=last)throw new AssertionError("stale position");
                    last=x;break;
                }
                if(!m[2].equals("55")||!m[3].equals("176"))throw new RuntimeException();
                if(++moves==1){
                    link.sleeping(true);link.send("SLEEP");
                    new Thread(()->{
                        try{
                            Thread.sleep(230);link.drop();
                            if(!standby.await(3,TimeUnit.SECONDS))System.exit(6);
                            link.sleeping(false);
                        }catch(InterruptedException ex){throw new AssertionError(ex);}
                    }).start();
                }else{link.end();done.countDown();}break;
        }
    }
    public void state(Link link,String text,boolean finished){if(finished)done.countDown();else if(text.contains("休眠"))standby.countDown();}
    public static void main(String[] args)throws Exception{
        var img=ImageIO.read(new File("obj/test-code.png"));
        int w=img.getWidth(),h=img.getHeight();
        var qr=new RGBLuminanceSource(w,h,img.getRGB(0,0,w,h,null,0,w));
        String[] info=new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(qr))).getText().split("\\|");
        var negative=new TestPhone();
        Link bad=new Link(info[1],"0000000000000000000000000000000000000000000000000000000000000000",info[3],"TestPhone",negative);
        bad.start();
        if(!negative.done.await(6,TimeUnit.SECONDS)||negative.paired>0||negative.code>0)System.exit(2);
        var ok=new TestPhone();
        if(args[0].equals("manual")){info[2]=info[2].substring(0,16);info[3]="manual";}
        Link good=new Link(info[1],info[2],info[3],"TestPhone",ok);
        good.start();
        if(!ok.done.await(16,TimeUnit.SECONDS)||ok.acks!=2||ok.moves!=2||ok.code!=1||ok.paired!=2||ok.stage!=3)System.exit(3);
        System.out.println("PASS 5000 position burst, final position, no stale moves, button down/up/back preserved.");
    }
}
