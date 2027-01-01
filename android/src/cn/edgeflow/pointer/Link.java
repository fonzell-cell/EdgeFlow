package cn.edgeflow.pointer;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.*;
import java.util.concurrent.*;
import javax.net.ssl.*;

/** Platform-independent transport, also exercised against the desktop binary by the test harness. */
public final class Link {
    public interface Events {
        void message(Link source, String[] fields);
        void state(Link source, String status, boolean finished);
    }
    public static final int PORT=42786;
    private static final String HEX="0123456789ABCDEF";
    static String hex(byte[] b){
        StringBuilder text=new StringBuilder(b.length*2);
        for(byte v:b) text.append(HEX.charAt((v>>4)&15)).append(HEX.charAt(v&15));
        return text.toString();
    }
    public static boolean local(String ip) {
        if(!ip.matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}"))return false;
        String[] p=ip.split("\\.");
        for(String part:p)if(Integer.parseInt(part)>255||!Integer.toString(Integer.parseInt(part)).equals(part))return false;
        int a=Integer.parseInt(p[0]), b=Integer.parseInt(p[1]);
        return ip.equals("127.0.0.1") || a==10 || a==192&&b==168 || a==172&&b>=16&&b<=31;
    }
    private final String ip, ticket, name, secret,hotspot;
    private volatile ServerSocket accepting;
    private volatile boolean asleep;
    public boolean direct(){return hotspot!=null;}
    public synchronized void sleeping(boolean state){
        asleep=state;
        if(!state)notifyAll();
    }
    public final String code;
    private volatile String pin;
    private final Events events;
    private volatile boolean stopped,paired;
    private int stage;
    private volatile Socket socket;
    private volatile BlockingQueue<String> out;
    private volatile int generation;
    public Link(String addr,String fingerprint,String invitation,String model,Events recipient) throws Exception {
        if(!local(addr))throw new IllegalArgumentException("仅支持局域网 IPv4 地址");
        int at=invitation.indexOf('@');
        hotspot=at<0?null:invitation.substring(at+1);
        if(at>=0){
            invitation=invitation.substring(0,at);
            if(!local(hotspot)||!invitation.matches("[0-9A-F]{32}")||fingerprint.length()!=64)
                throw new IllegalArgumentException("请重新扫描热点码");
        }
        if(!fingerprint.matches("[0-9A-F]{16}|[0-9A-F]{64}") ||
                (!invitation.equals("manual")&&!invitation.matches("[0-9A-F]{32}")))throw new IllegalArgumentException("请核对配对信息");
        ip=addr;pin=fingerprint;ticket=invitation;events=recipient;
        name=Base64.getEncoder().encodeToString(model.getBytes(StandardCharsets.UTF_8));
        byte[] token=new byte[32];new SecureRandom().nextBytes(token);
        secret=hex(token);code=hex(MessageDigest.getInstance("SHA-256").digest(token)).substring(0,6);
    }
    public void start(){new Thread(this::loop,"EdgeFlow link").start();}
    public void send(String line) {
        BlockingQueue<String> q=out;
        if(!stopped&&q!=null&&!q.offer(line))drop();
    }
    public void drop(){
        final Socket s=socket;
        if(s!=null)new Thread(()->close(s),"Close connection").start();
    }
    private static void close(Socket s){try{s.close();}catch(IOException ignored){}}
    public void end(){
        stopped=true;sleeping(false);
        ServerSocket server=accepting;
        if(server!=null)new Thread(()->{try{server.close();}catch(IOException ignored){}},"Stop hotspot pairing").start();
        final BlockingQueue<String> q=out;
        if(q!=null){q.clear();q.offer("STOP");}
        final Socket s=socket;
        if(s!=null)new Thread(()->{try{Thread.sleep(140);}catch(InterruptedException ignored){}close(s);}).start();
    }
    public int epoch(){return generation;}
    private SSLSocketFactory pinnedFactory()throws GeneralSecurityException {
        X509TrustManager verifier=new X509TrustManager(){
            public X509Certificate[] getAcceptedIssuers(){return new X509Certificate[0];}
            public void checkClientTrusted(X509Certificate[] c,String t)throws CertificateException{throw new CertificateException();}
            public void checkServerTrusted(X509Certificate[] c,String t)throws CertificateException{
                if(c==null||c.length==0)throw new CertificateException();
                try{
                    String found=hex(MessageDigest.getInstance("SHA-256").digest(c[0].getEncoded()));
                    if(!found.startsWith(pin))throw new CertificateException("Fingerprint mismatch");
                    pin=found;
                }catch(NoSuchAlgorithmException ex){throw new CertificateException(ex);}
            }
        };
        SSLContext context=SSLContext.getInstance("TLS");
        context.init(null,new TrustManager[]{verifier},new SecureRandom());
        return context.getSocketFactory();
    }
    private void writer(SSLSocket s,BlockingQueue<String> q){
        try{
            OutputStream tx=s.getOutputStream();
            for(;;){
                String line=q.take();tx.write((line+"\n").getBytes(StandardCharsets.US_ASCII));tx.flush();
                if(line.equals("STOP"))return;
            }
        }catch(IOException|InterruptedException ignored){}finally{close(s);}
    }
    private Socket connect()throws IOException{
        if(!direct()){
            Socket raw=new Socket();socket=raw;
            try{raw.connect(new InetSocketAddress(ip,PORT),4300);return raw;}
            catch(IOException|RuntimeException ex){close(raw);throw ex;}
        }
        // Listen on the hotspot interface only, for the exact peer from the confirmed QR.
        InetAddress allowed=InetAddress.getByName(ip);
        try(ServerSocket server=new ServerSocket()){
            accepting=server;server.setReuseAddress(true);
            server.bind(new InetSocketAddress(hotspot,PORT+1),2);
            long end=System.nanoTime()+TimeUnit.SECONDS.toNanos(paired?16:24);
            while(!stopped){
                long left=TimeUnit.NANOSECONDS.toMillis(end-System.nanoTime());
                if(left<1)break;
                server.setSoTimeout((int)left);
                Socket candidate=server.accept();
                if(allowed.equals(candidate.getInetAddress()))return candidate;
                close(candidate);
            }
        }finally{accepting=null;}
        throw new SocketTimeoutException();
    }
    private void session()throws Exception{
        stage=0;
        int connection=++generation;
        try(Socket raw=connect()){
            socket=raw;
            if(stopped)return;
            raw.setTcpNoDelay(true);raw.setKeepAlive(true);
            stage=1;
            try(SSLSocket tls=(SSLSocket)pinnedFactory().createSocket(raw,ip,PORT,true)){
                socket=tls;
                tls.setSoTimeout(5500);
                tls.setEnabledProtocols(new String[]{"TLSv1.2"});
                tls.startHandshake();
                stage=2;
                if(stopped)return;
                BlockingQueue<String> q=new ArrayBlockingQueue<>(32);
                out=q;
                Thread write=new Thread(()->writer(tls,q),"EdgeFlow send");
                write.start();
                try{
                    send("EF1 "+(paired?"resume":ticket)+" "+secret+" "+name+" "+(paired?"resume":"pair"));
                    BufferedReader input=new BufferedReader(new InputStreamReader(tls.getInputStream(),StandardCharsets.US_ASCII));
                    boolean ready=false;
                    for(;;){
                        String msg=input.readLine();
                        if(stopped)return;
                        if(msg==null||msg.length()>140)throw new EOFException();
                        String[] m=msg.split(" ");
                        if(!ready&&m.length==3&&m[0].equals("WAIT")&&m[2].equals(code)){
                            stage=3;tls.setSoTimeout(48000);events.message(this,m);continue;
                        }
                        if(!ready&&m.length==2&&m[0].equals("OK")){
                            stage=4;ready=true;paired=true;tls.setSoTimeout(2000);events.message(this,m);continue;
                        }
                        if(!ready||generation!=connection)throw new IOException();
                        if("REST".equals(m[0])){tls.setSoTimeout(asleep?125000:3000);continue;}
                        if("PING".equals(m[0])&&!asleep&&tls.getSoTimeout()!=3000)tls.setSoTimeout(3000);
                        events.message(this,m);
                    }
                }finally{write.interrupt();out=null;}
            }
        }finally{generation++;socket=null;}
    }
    private void loop(){
        String reason="连接已关闭，请在电脑重新配对";
        int attempts=0;
        while(!stopped){
            long start=System.currentTimeMillis();
            try{session();}
            catch(SSLHandshakeException ex){reason="无法核验电脑身份，请重新扫码";break;}
            catch(SecurityException ex){reason="系统限制联网，请检查应用设置";break;}
            catch(Exception ex){
                if(stage==0&&direct())reason="热点直连未接通，请确认本机开着热点，电脑连着它";
                else if(stage==0)reason=(ex instanceof ConnectException?"电脑拒绝连接，请打开配对窗口":"未连到 "+ip+"，请点连接助手核对网络");
                else if(stage==1)reason="已连到端口，但加密握手未完成";
                else if(stage==2)reason="配对窗口无效，请重新扫码";
                else if(stage==3)reason="电脑未确认或配对已超时";
                else reason="连接已中断，请检查网络后重新扫码";
            }
            if(stopped)return;
            if(!paired)break;
            if(stage==2||stage==3)break;
            if(System.currentTimeMillis()-start>10000)attempts=0;
            if(asleep){
                events.state(this,"休眠中，解锁后将自动恢复连接",false);
                synchronized(this){
                    try{while(asleep&&!stopped)wait();}catch(InterruptedException ex){break;}
                }
                attempts=0;continue;
            }
            if(++attempts>12)break;
            events.state(this,"正在恢复连接 "+attempts+"/12",false);
            try{Thread.sleep(Math.min(5000L,500L*attempts));}catch(InterruptedException ex){break;}
        }
        if(!stopped)events.state(this,reason,true);
    }
}
