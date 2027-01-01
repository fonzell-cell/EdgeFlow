package cn.edgeflow.pointer;
import android.content.*;
public final class StopReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context c, Intent i) {
        MouseService svc=MouseService.current;
        if(svc!=null) svc.stop("已从手机断开");
    }
}
