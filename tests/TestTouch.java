package cn.edgeflow.pointer;

class TestTouch {
    static void require(boolean value,String test){if(!value)throw new AssertionError(test);}
    public static void main(String[] args){
        require(!WindowPolicy.blocked("com.android.systemui","com.android.systemui.shade.NotificationShadeWindowView"),"notification shade");
        require(!WindowPolicy.blocked("com.android.systemui","android.widget.FrameLayout"),"vendor status bar");
        require(WindowPolicy.blocked("com.android.systemui","BiometricDialog"),"biometric blocked");
        require(WindowPolicy.blocked("com.android.systemui","KeyguardStatusBar"),"keyguard blocked");
        require(WindowPolicy.blocked("com.android.permissioncontroller","GrantPermissionsActivity"),"permissions blocked");
        TouchQueue q=new TouchQueue();
        q.press(42,88,0);q.move(46,89);
        require(q.poll(55)==null,"hold pending");
        q.release(45,86);q.move(300,300);
        TouchQueue.Stroke tap=q.poll(65);
        require(tap.sx==42&&tap.tx==42&&tap.ty==88&&!tap.more&&!tap.continuing,"tap stays fixed");
        q.press(4,7,110);q.release(4,7);q.press(8,9,130);q.release(8,9);q.back(150);
        require(q.poll(156).tx==4&&q.poll(192).tx==8&&q.poll(228).kind==TouchQueue.BACK,"double click then right click");
        q.press(30,20,300);q.move(40,220);
        TouchQueue.Stroke first=q.poll(312);require(first.more&&first.ty==220,"drag start");
        q.move(42,400);TouchQueue.Stroke second=q.poll(332);
        require(second.more&&second.continuing&&second.sy==220&&second.ty==400,"follow finger");
        q.release(40,495);q.move(45,900);
        TouchQueue.Stroke end=q.poll(360);
        require(!end.more&&end.continuing&&end.sy==400&&end.ty==495,"release frozen");
        q.press(10,10,500);require(q.poll(500+TouchQueue.HOLD_MS).more,"long press");
        q.release(10,10);require(!q.poll(501+TouchQueue.HOLD_MS).more,"lift");
        q.press(50,90,702);q.release(50,400);TouchQueue.Stroke swipe=q.poll(740);
        require(!swipe.more&&!swipe.continuing&&swipe.sy==90&&swipe.ty==400,"quick swipe");
        q.scroll(38,48,120,800);q.scroll(38,48,240,805);q.scroll(38,48,-120,810);
        require(q.poll(850).steps==2,"wheel merge");
        q.scroll(25,50,-120,900);q.back(920);require(q.poll(945).steps==-1&&q.poll(1080).kind==TouchQueue.BACK,"wheel before back");
        q.back(1090);require(q.poll(2000)==null,"stale action rejected");
        q.press(5,2,2010);q.move(5,60);q.clear();require(q.poll(2020)==null,"session reset");
        for(int k=0;k<100;k++){
            q.tap(315,520,3000+k);
            TouchQueue.Stroke t=q.poll(3000+k);
            require(t.ms==28&&!t.more&&!t.continuing&&t.sx==t.tx&&t.sy==t.ty,"atomic tablet tap");
        }
        q.press(42,50,4200);q.commit();require(q.poll(4200).more,"intentional hold");
        q.release(42,50);require(!q.poll(4230).more,"explicit hold ends");
        System.out.println("PASS 100 atomic tablet taps, tap jitter, double click, right back, drag continuity, quick swipe, long hold, scroll, release, session reset.");
    }
}
