package cn.edgeflow.pointer;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.provider.Settings;
import android.text.*;
import android.view.*;
import android.widget.*;
import java.util.Locale;

public final class MainActivity extends Activity {
    static final int INK=0xff153d35, MUTE=0xff526961, GREEN=0xff146a56, SOFT=0xffe2f4eb;
    final Handler main=new Handler(Looper.getMainLooper());
    LinearLayout content,pair,session;
    TextView status,permissions,sessionInfo;
    Button allow,scan,pause;
    private int dp(float v){return (int)(getResources().getDisplayMetrics().density*v+.5f);}
    private GradientDrawable box(int color,int radius){
        GradientDrawable bg=new GradientDrawable();bg.setColor(color);bg.setCornerRadius(dp(radius));return bg;
    }
    private LinearLayout column(int color){
        LinearLayout c=new LinearLayout(this);c.setOrientation(LinearLayout.VERTICAL);
        c.setBackground(box(color,22));c.setPadding(dp(20),dp(18),dp(20),dp(20));return c;
    }
    private void add(LinearLayout parent,View child,int margin){
        LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);lp.topMargin=dp(margin);parent.addView(child,lp);
    }
    private TextView label(LinearLayout p,String str,int size,int color,boolean bold,int space){
        TextView t=new TextView(this);t.setText(str);t.setTextSize(size);t.setTextColor(color);t.setLineSpacing(dp(3),1f);
        t.setTypeface(Typeface.DEFAULT,bold?Typeface.BOLD:Typeface.NORMAL);
        add(p,t,space);return t;
    }
    private Button button(LinearLayout p,String title,boolean primary,View.OnClickListener action){
        Button b=new Button(this);b.setText(title);b.setTextSize(16);b.setAllCaps(false);
        b.setTextColor(primary?Color.WHITE:GREEN);b.setBackground(box(primary?GREEN:SOFT,14));b.setMinHeight(dp(52));
        b.setPadding(dp(8),dp(9),dp(8),dp(9));b.setOnClickListener(action);
        add(p,b,12);return b;
    }
    @Override protected void onCreate(Bundle saved){
        super.onCreate(saved);
        ScrollView scroll=new ScrollView(this);scroll.setFillViewport(true);scroll.setFitsSystemWindows(true);
        content=new LinearLayout(this);content.setOrientation(LinearLayout.VERTICAL);
        scroll.addView(content,new ScrollView.LayoutParams(-1,-2));
        int pad=dp(20);
        content.setPadding(pad,dp(28),pad,dp(36));
        scroll.setOnApplyWindowInsetsListener((v,insets)->{
            int side=Math.max(dp(20),(getResources().getDisplayMetrics().widthPixels-dp(580))/2);
            content.setPadding(side+insets.getSystemWindowInsetLeft(),dp(24)+insets.getSystemWindowInsetTop(),
                side+insets.getSystemWindowInsetRight(),dp(40)+insets.getSystemWindowInsetBottom());return insets;
        });
        label(content,"越界    EdgeFlow",27,INK,true,0);
        label(content,"用电脑鼠标，操作这块屏幕",15,MUTE,false,4);
        LinearLayout hero=column(INK);add(content,hero,22);
        label(hero,"●  设备状态",13,0xff92ebc7,true,0);
        status=label(hero,"尚未连接",21,Color.WHITE,true,9);
        label(hero,Build.MODEL+"   /   Android "+Build.VERSION.RELEASE+"   /   v0.3.0",13,0xffbee9d7,false,10);
        button(hero,"连接助手  ·  查看手机 IP 和网络设置",false,v->networkHelp());
        pair=column(Color.WHITE);add(content,pair,14);
        label(pair,"连接电脑",20,INK,true,0);
        permissions=label(pair,"",14,MUTE,false,10);
        allow=button(pair,"开启鼠标服务",true,v->permissions());
        scan=button(pair,"扫码配对",true,v->scan());
        button(pair,"手动输入电脑地址",false,v->manual());
        session=column(Color.WHITE);add(content,session,14);
        sessionInfo=label(session,"",16,INK,true,0);
        pause=button(session,"暂停控制",false,v->{MouseService s=MouseService.current;if(s!=null)s.toggle();refresh();});
        button(session,"停止连接",true,v->{MouseService s=MouseService.current;if(s!=null)s.stop("已断开连接");refresh();});
        LinearLayout tips=column(Color.WHITE);add(content,tips,14);
        label(tips,"自然返回",17,INK,true,0);
        label(tips,"从手机靠近电脑的那条边移回。左键轻触或按住拖动，滚轮滑动。右键单击返回，按住移动可滑动。键盘留在电脑上。",14,MUTE,false,7);
        label(tips,"仅在可信局域网使用。息屏暂停控制并保留配对，解锁后自动恢复。系统设置等敏感页面暂停控制。请勿授权陌生电脑。",13,MUTE,false,12);
        label(content,"仅传鼠标操作   ·   不投屏   ·   不同步剪贴板",12,MUTE,false,18).setGravity(Gravity.CENTER);
        setContentView(scroll);refresh();
    }
    void refresh(){
        MouseService s=MouseService.current;
        boolean linked=s!=null&&s.link!=null, ready=s!=null&&s.canNotify();
        if(!status.getText().toString().equals(MouseService.status))status.setText(MouseService.status);
        pair.setVisibility(linked?View.GONE:View.VISIBLE);
        session.setVisibility(linked?View.VISIBLE:View.GONE);
        String msg=s==null?"先授权鼠标服务，再与电脑配对。":!ready?"请允许显示通知，以便随时停止连接。":"在同一局域网内，打开电脑端并选择左、上、右任一位置。";
        if(!permissions.getText().toString().equals(msg))permissions.setText(msg);
        allow.setText(s==null?"开启鼠标服务":"允许连接通知");
        allow.setVisibility(ready?View.GONE:View.VISIBLE);
        scan.setVisibility(ready?View.VISIBLE:View.GONE);
        if(linked){
            sessionInfo.setText(s.connected()?"已连接   ·   "+s.link.code:"本次校验码   "+s.link.code);
            pause.setVisibility(s.connected()?View.VISIBLE:View.GONE);
            pause.setText(s.paused()?"恢复控制":"暂停控制");
        }
    }
    final Runnable tick=new Runnable(){public void run(){refresh();main.postDelayed(this,450);}};
    @Override protected void onResume(){super.onResume();tick.run();}
    @Override protected void onPause(){main.removeCallbacks(tick);super.onPause();}
    void explainError(String s){Toast.makeText(this,s,Toast.LENGTH_LONG).show();}
    void networkHelp(){
        new AlertDialog.Builder(this).setTitle("连接助手").setMessage(ConnectionInfo.summary(this))
            .setPositiveButton("Wi-Fi 设置",(d,w)->openSettings(new Intent(Settings.ACTION_WIFI_SETTINGS)))
            .setNeutralButton("应用设置",(d,w)->openSettings(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,Uri.parse("package:"+getPackageName()))))
            .setNegativeButton("关闭",null).show();
    }
    void openSettings(Intent i){
        try{startActivity(i);}catch(RuntimeException ex){explainError("请打开系统设置查看网络");}
    }
    void permissions(){
        if(MouseService.current==null){
            new AlertDialog.Builder(this).setTitle("允许鼠标操作这台设备？")
            .setMessage("越界使用安卓无障碍服务。连接后，你确认的电脑可以点击、滑动和执行返回，可能影响其他应用。\n\n服务仅在本机判断前台应用以暂停部分系统页面，无需读取页面文字，不上传应用名称，不录屏。\n\n不同意可直接取消。你可以在通知栏停止连接，或在系统无障碍设置中关闭服务。")
            .setNegativeButton("取消",null).setPositiveButton("同意并前往设置",(d,w)->{
                try{startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));}
                catch(ActivityNotFoundException ex){explainError("请在系统设置中搜索无障碍，找到越界鼠标");}
            }).show();
        }else if(Build.VERSION.SDK_INT>=33&&checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED&&
            !getPreferences(0).getBoolean("asked",false)){
            getPreferences(0).edit().putBoolean("asked",true).apply();
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS},15);
        }else{
            try{startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE,getPackageName()));}
            catch(ActivityNotFoundException ex){startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,Uri.parse("package:"+getPackageName())));}
        }
    }
    boolean available(){
        MouseService s=MouseService.current;
        if(s==null||!s.canNotify()){permissions();return false;}
        return s.link==null;
    }
    void scan(){
        if(!available())return;
        if(checkSelfPermission(android.Manifest.permission.CAMERA)!=PackageManager.PERMISSION_GRANTED){
            requestPermissions(new String[]{android.Manifest.permission.CAMERA},16);return;
        }
        startActivityForResult(new Intent(this,Scanner.class),17);
    }
    @Override public void onRequestPermissionsResult(int req,String[] p,int[] g){
        super.onRequestPermissionsResult(req,p,g);
        if(req==16&&g.length>0&&g[0]==PackageManager.PERMISSION_GRANTED)scan();
        else if(req==16)explainError("无需相机也可使用手动配对");
    }
    @Override protected void onActivityResult(int req,int result,Intent data){
        super.onActivityResult(req,result,data);
        if(req==17&&result==RESULT_OK&&data!=null){
            String[] parts=data.getStringExtra("qr").split("\\|",-1);
            if(parts.length==4&&parts[0].equals("EF1"))connect(parts[1],parts[2],parts[3]);
            else explainError("这不是越界的配对码");
        }
    }
    void manual(){
        if(!available())return;
        LinearLayout box=column(Color.WHITE);
        label(box,"请按电脑配对窗口中的信息填写",14,MUTE,false,0);
        EditText address=new EditText(this);address.setHint("电脑 IPv4 地址");address.setSingleLine(true);
        address.setInputType(InputType.TYPE_CLASS_PHONE);add(box,address,8);
        EditText pin=new EditText(this);pin.setHint("16 位电脑指纹");pin.setSingleLine(true);
        pin.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        pin.setFilters(new InputFilter[]{new InputFilter.LengthFilter(16)});add(box,pin,5);
        AlertDialog d=new AlertDialog.Builder(this).setTitle("手动配对").setView(box)
            .setPositiveButton("下一步",null).setNegativeButton("取消",null).show();
        d.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            String ip=address.getText().toString().trim(), hash=pin.getText().toString().trim().toUpperCase(Locale.ROOT);
            if(!Link.local(ip)){address.setError("请输入电脑窗口中的局域网地址");return;}
            if(!hash.matches("[0-9A-F]{16}")){pin.setError("请填写 16 位指纹");return;}
            d.dismiss();connect(ip,hash,"manual");
        });
    }
    void connect(String ip,String pin,String ticket){
        if(!Link.local(ip)||!pin.matches("[0-9A-F]{16}|[0-9A-F]{64}")){explainError("无效的配对信息");return;}
        new AlertDialog.Builder(this).setTitle("允许这台电脑控制鼠标？")
            .setMessage((ticket.contains("@")?"热点直连 · 本机将等待该电脑连接\n":"")+ip+"\n电脑指纹  "+pin.substring(0,16)+"\n\n请先确认指纹一致。连接后，只有本次会话可控制手机。")
            .setNegativeButton("取消",null).setPositiveButton("允许本次连接",(d,w)->{
                if(!available())return;
                try{MouseService.current.begin(ip,pin,ticket);refresh();}
                catch(Exception ex){explainError("无法发起连接，请重新配对");}
            }).show();
    }
}
