package cn.edgeflow.pointer;

import android.accessibilityservice.*;
import android.app.*;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.os.*;
import android.util.DisplayMetrics;
import android.view.*;
import android.widget.FrameLayout;
import android.view.accessibility.AccessibilityEvent;

public final class MouseService extends AccessibilityService implements Link.Events {
    static MouseService current;
    static String status="尚未连接";
    static final String CHANNEL="edgeflow_session";
    static final int NOTE=27;
    static final String[] SIDE={"左侧","上方","右侧"};
    final Handler main=new Handler(Looper.getMainLooper());
    Link link;
    private NotificationManager notifications;
    private WindowManager wm;
    private Cursor cursor;
    private FrameLayout overlay;
    private int width,height,session=-1,side,gestureVersion;
    private float density,x,y;
    private boolean paired,protectedPage,busy,paused,registered,asleep;
    private long lastHeartbeat;
    private GestureDescription.StrokeDescription previous;
    private float endX,endY;
    private final TouchQueue touches=new TouchQueue();
    private final Runnable pump=this::drain;
    private boolean frameQueued;
    private final Runnable drawPointer=()->{
        frameQueued=false;
        if(cursor==null)return;
        cursor.setTranslationX(x-2*density);cursor.setTranslationY(y-2*density);
    };
    private final BroadcastReceiver screen=new BroadcastReceiver(){
        public void onReceive(Context c,Intent i){
            if(link==null)return;
            setSleep(Intent.ACTION_SCREEN_OFF.equals(i.getAction())||locked());
            main.postDelayed(checkLock,400);
        }
    };
    private final Runnable checkLock=()->{if(link!=null)setSleep(locked());};
    private void setSleep(boolean value){
        if(link==null||asleep==value)return;
        asleep=value;link.sleeping(value);
        if(value){
            leave();
            if(paired)link.send("SLEEP");
            show("息屏待机 · 解锁后自动恢复");
        }else if(paired){
            lastHeartbeat=SystemClock.elapsedRealtime();
            link.send("WAKE");announce();
        }else show("正在恢复连接…");
    }
    @Override protected void onServiceConnected(){
        current=this;wm=getSystemService(WindowManager.class);
        notifications=getSystemService(NotificationManager.class);
        NotificationChannel channel=new NotificationChannel(CHANNEL,"鼠标连接",NotificationManager.IMPORTANCE_LOW);
        channel.setShowBadge(false);notifications.createNotificationChannel(channel);
        if(!registered){
            IntentFilter f=new IntentFilter(Intent.ACTION_SCREEN_OFF);
            f.addAction(Intent.ACTION_SCREEN_ON);f.addAction(Intent.ACTION_USER_PRESENT);
            if(Build.VERSION.SDK_INT>=33)registerReceiver(screen,f,Context.RECEIVER_NOT_EXPORTED);
            else registerReceiver(screen,f);
            registered=true;
        }
        metrics();
    }
    boolean canNotify(){
        NotificationChannel channel=notifications.getNotificationChannel(CHANNEL);
        return notifications.areNotificationsEnabled()&&channel!=null&&channel.getImportance()!=NotificationManager.IMPORTANCE_NONE;
    }
    private void show(String text){
        status=text;
        if(link==null)return;
        int flags=PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT;
        PendingIntent open=PendingIntent.getActivity(this,0,new Intent(this,MainActivity.class),flags);
        PendingIntent quit=PendingIntent.getBroadcast(this,1,new Intent(this,StopReceiver.class),flags);
        Notification n=new Notification.Builder(this,CHANNEL).setSmallIcon(R.drawable.arrow)
            .setContentTitle("越界鼠标 · 本机已开启连接").setContentText(text)
            .setOngoing(true).setOnlyAlertOnce(true).setContentIntent(open).setDeleteIntent(quit)
            .setVisibility(Notification.VISIBILITY_PRIVATE)
            .addAction(new Notification.Action.Builder(android.graphics.drawable.Icon.createWithResource(this,R.drawable.arrow),"停止连接",quit).build()).build();
        notifications.notify(NOTE,n);
    }
    void begin(String ip,String pin,String ticket)throws Exception {
        if(link!=null)throw new IllegalStateException("请先断开原有连接");
        if(!canNotify())throw new IllegalStateException("请允许连接通知，以便随时停止");
        Link next=new Link(ip,pin,ticket,Build.MODEL+"",this);
        link=next;paused=false;paired=false;asleep=false;
        show(next.direct()?"热点直连 · 等待电脑接入…":"正在核验电脑身份…");link.start();
        main.removeCallbacks(watchdog);main.postDelayed(watchdog,350);
    }
    final Runnable watchdog=new Runnable(){
        public void run(){
            if(link==null)return;
            if(!canNotify()){stop("连接通知已关闭，已停止连接");return;}
            setSleep(locked());
            if(paired&&!asleep&&SystemClock.elapsedRealtime()-lastHeartbeat>1800){
                paired=false;leave();link.drop();show("网络中断，已释放鼠标");
            }
            main.postDelayed(this,asleep?4500:350);
        }
    };
    boolean locked(){return getSystemService(KeyguardManager.class).isDeviceLocked()||
        getSystemService(KeyguardManager.class).isKeyguardLocked()||
        !getSystemService(PowerManager.class).isInteractive();}
    void stop(String text){
        Link old=link; link=null;paired=false;paused=false;leave();
        if(old!=null)old.end();
        main.removeCallbacks(watchdog);main.removeCallbacks(checkLock);asleep=false;
        if(notifications!=null)notifications.cancel(NOTE);
        status=text;
    }
    void toggle(){paused=!paused;if(paired)announce();}
    boolean paused(){return paused;}
    boolean connected(){return paired;}
    @Override public void state(Link source,String text,boolean finished){
        main.post(()->{
            if(source!=link)return;
            paired=false;leave();
            if(finished)stop(text);else show(text);
        });
    }
    @Override public void message(Link source,String[] m){
        int epoch=source.epoch();
        main.post(()->{
            if(source!=link||source.epoch()!=epoch)return;
            try{receive(m);}catch(RuntimeException ex){stop("控制出现异常，已安全断开");}
        });
    }
    private void receive(String[] m){
        if(m[0].equals("WAIT")){
            side=Integer.parseInt(m[1]);show("请在电脑核对  "+link.code+"  ·  "+SIDE[side]);return;
        }
        if(m[0].equals("OK")){
            side=Integer.parseInt(m[1]);paired=true;lastHeartbeat=SystemClock.elapsedRealtime();announce();return;
        }
        if(!paired)return;
        if(m[0].equals("PING")){
            lastHeartbeat=SystemClock.elapsedRealtime();
            setSleep(locked());
            link.send("PONG");return;
        }
        int mark=Integer.parseInt(m[1]);
        if(m[0].equals("L")){if(session==mark)leave();return;}
        if(asleep||paused||protectedPage||(!m[0].equals("M")&&locked())){link.send("R "+mark);leave();return;}
        if(m[0].equals("E")){
            leave();session=mark;place(m);
            if(cursor==null){link.send("R "+mark);return;}
            link.send("A "+mark);
            show("电脑正在控制鼠标 · "+SIDE[side]);return;
        }
        if(session!=mark)return;
        place(m);
        long now=SystemClock.uptimeMillis();
        switch(m[0]){
            case "T":touches.tap(x,y,now);break;
            case "D":
                touches.press(x,y,now);
                if(m.length>4&&m[4].equals("1"))touches.commit();
                main.postDelayed(pump,TouchQueue.HOLD_MS);break;
            case "M":touches.move(x,y);break;
            case "U":touches.release(x,y);break;
            case "B":touches.back(now);break;
            case "W":touches.scroll(x,y,Integer.parseInt(m[4]),now);break;
            default:return;
        }
        drain();
    }
    private void metrics(){
        DisplayMetrics dm=new DisplayMetrics();
        wm.getDefaultDisplay().getRealMetrics(dm);
        width=dm.widthPixels;height=dm.heightPixels;density=dm.density;
    }
    private void announce(){
        if(!paired||link==null)return;
        leave();metrics();
        if(asleep||locked()){
            asleep=true;link.sleeping(true);link.send("SLEEP");show("息屏待机 · 解锁后自动恢复");
        }else if(paused||protectedPage){
            link.send("OFF");show(paused?"已暂停 · 在手机中恢复":"系统界面暂停控制，请切回普通应用");
        }else{
            boolean tablet=getResources().getConfiguration().smallestScreenWidthDp>=600;
            int slop=Math.max(ViewConfiguration.get(this).getScaledTouchSlop(),Math.round((tablet?10:6)*density));
            link.send("CAP "+Math.max(5,Math.min(slop,80))+" "+(tablet?500:350));
            link.send("SIZE "+width+" "+height);show("已就绪 · 电脑"+SIDE[side]+" · "+width+" × "+height);
        }
    }
    @Override public void onConfigurationChanged(Configuration c){
        super.onConfigurationChanged(c);
        if(paired){leave();link.send("OFF");main.postDelayed(this::announce,300);}
    }
    @Override public void onAccessibilityEvent(AccessibilityEvent event){
        if(event.getEventType()!=AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED||event.getPackageName()==null)return;
        boolean block=WindowPolicy.blocked(event.getPackageName().toString(),String.valueOf(event.getClassName()));
        if(block!=protectedPage){protectedPage=block;if(paired)announce();}
    }
    private void place(String[] m){
        x=Math.min(width-1,Math.max(0,Integer.parseInt(m[2])));
        y=Math.min(height-1,Math.max(0,Integer.parseInt(m[3])));
        if(cursor==null){
            overlay=new FrameLayout(this);
            overlay.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
            overlay.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
            cursor=new Cursor(this);
            int d=(int)(density*28+0.5f);
            overlay.addView(cursor,new FrameLayout.LayoutParams(d,d,Gravity.LEFT|Gravity.TOP));
            WindowManager.LayoutParams params=new WindowManager.LayoutParams(-1,-1,WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE|
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN|WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED,
                PixelFormat.TRANSLUCENT);
            if(Build.VERSION.SDK_INT>=30)params.setFitInsetsTypes(0);
            if(Build.VERSION.SDK_INT>=28)params.layoutInDisplayCutoutMode=Build.VERSION.SDK_INT>=30?
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS:WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
            params.gravity=Gravity.TOP|Gravity.LEFT;
            touches.slop=Math.max(4,Math.min(6*density,ViewConfiguration.get(this).getScaledTouchSlop()));
            drawPointer.run();wm.addView(overlay,params);
        }else if(!frameQueued){
            frameQueued=true;
            overlay.postOnAnimation(drawPointer);
        }
    }
    private static final class Cursor extends View {
        final Paint pen=new Paint(Paint.ANTI_ALIAS_FLAG);
        final Path arrow=new Path();
        Cursor(Context c){
            super(c);setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            arrow.moveTo(2,2);arrow.lineTo(23,15);arrow.lineTo(12,17);arrow.lineTo(6,26);arrow.close();
        }
        @Override protected void onDraw(Canvas canvas){
            float d=getWidth()/28f;canvas.scale(d,d);
            pen.setStyle(Paint.Style.STROKE);pen.setStrokeJoin(Paint.Join.ROUND);pen.setStrokeWidth(3);
            pen.setColor(0xff103e35);canvas.drawPath(arrow,pen);
            pen.setStyle(Paint.Style.FILL);pen.setColor(0xffa0ffcb);canvas.drawPath(arrow,pen);
        }
    }
    private void leave(){
        boolean wasActive=session>=0;session=-1;
        if(overlay!=null){
            overlay.removeCallbacks(drawPointer);
            try{wm.removeViewImmediate(overlay);}catch(RuntimeException ignored){}
            cursor=null;overlay=null;frameQueued=false;
        }
        cancelTouch();
        if(wasActive&&paired&&link!=null)show("已就绪 · 电脑"+SIDE[side]);
    }
    private void cancelTouch(){
        gestureVersion++;busy=false;touches.clear();main.removeCallbacks(pump);
        if(previous!=null){
            try{
                Path path=new Path();path.moveTo(endX,endY);
                GestureDescription.StrokeDescription last=previous.continueStroke(path,0,10,false);
                dispatchGesture(new GestureDescription.Builder().addStroke(last).build(),null,null);
            }catch(RuntimeException ignored){}
        }
        previous=null;
    }
    private void resetTouch(){
        gestureVersion++;previous=null;busy=false;touches.clear();main.removeCallbacks(pump);
    }
    private void drain(){
        if(session<0||busy||asleep||paused||protectedPage)return;
        TouchQueue.Stroke s=touches.poll(SystemClock.uptimeMillis());
        if(s==null)return;
        if(locked()){setSleep(true);return;}
        if(s.kind==TouchQueue.BACK){
            performGlobalAction(GLOBAL_ACTION_BACK);
            main.post(pump);return;
        }
        try{
            float sx=s.sx,sy=s.sy,tx=s.tx,ty=s.ty;
            int duration=s.ms;
            if(s.kind==TouchQueue.WHEEL){
                float len=Math.min(height*.38f,(48+Math.abs(s.steps)*34)*density);
                float base=Math.max(height*.12f+len/2,Math.min(s.sy,height*.88f-len/2));
                float offset=s.steps>0?len/2:-len/2;
                sx=tx=Math.max(width*.06f,Math.min(s.sx,width*.94f));
                sy=base-offset;ty=base+offset;duration=105+Math.abs(s.steps)*12;
            }
            Path path=new Path();path.moveTo(sx,sy);
            if(tx!=sx||ty!=sy)path.lineTo(tx,ty);
            GestureDescription.StrokeDescription part=s.continuing?
                previous.continueStroke(path,0,duration,s.more):
                new GestureDescription.StrokeDescription(path,0,duration,s.more);
            previous=s.more?part:null;
            endX=tx;endY=ty;
            busy=true;final int version=++gestureVersion;
            boolean accepted=dispatchGesture(new GestureDescription.Builder().addStroke(part).build(),new GestureResultCallback(){
                @Override public void onCompleted(GestureDescription g){
                    if(version!=gestureVersion)return;
                    busy=false;drain();
                }
                @Override public void onCancelled(GestureDescription g){
                    if(version==gestureVersion)resetTouch();
                }
            },main);
            if(!accepted)resetTouch();
        }catch(RuntimeException ex){resetTouch();}
    }
    @Override public void onInterrupt(){
        cancelTouch();
        if(link!=null)setSleep(locked());
    }
    private void cleanup(){
        stop("服务已关闭");
        if(registered){unregisterReceiver(screen);registered=false;}
        if(current==this)current=null;
    }
    @Override public boolean onUnbind(Intent i){cleanup();return super.onUnbind(i);}
    @Override public void onDestroy(){cleanup();super.onDestroy();}
}
