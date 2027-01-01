package cn.edgeflow.pointer;

import android.content.Context;
import android.net.*;
import java.net.*;
import java.util.*;

final class ConnectionInfo {
    static String summary(Context context) {
        Set<String> ips=new LinkedHashSet<>();
        boolean wifi=false;
        try{
            ConnectivityManager cm=context.getSystemService(ConnectivityManager.class);
            for(Network net:cm.getAllNetworks()){
                NetworkCapabilities caps=cm.getNetworkCapabilities(net);
                if(caps==null||!caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI))continue;
                wifi=true;
                LinkProperties props=cm.getLinkProperties(net);
                if(props!=null)for(LinkAddress entry:props.getLinkAddresses())add(ips,entry.getAddress());
            }
        }catch(Exception ignored){}
        try{
            for(NetworkInterface it:Collections.list(NetworkInterface.getNetworkInterfaces())){
                String name=it.getName().toLowerCase(Locale.ROOT);
                if(!it.isUp()||!name.matches("(wlan|ap|swlan|softap|wifi|eth|bridge|br|rndis).*"))continue;
                for(InetAddress a:Collections.list(it.getInetAddresses()))add(ips,a);
            }
        }catch(Exception ignored){}
        String result=ips.isEmpty()?"未查到手机局域网 IPv4，可在 Wi-Fi 详情或热点设置里确认。":
            "手机 IPv4  "+String.join("  /  ",ips);
        return result+"\n\n"+(wifi?"已检测到 Wi-Fi。请确认手机与电脑能互访。":
                "未检测到 Wi-Fi 连接。如果手机正在开热点，让电脑连接该热点即可。仅用移动数据不能直连其他网络下的电脑。")+
            "\n\n电脑开热点时，手机连它，电脑端选热点网卡。手机开热点时，电脑端选 WLAN。换网络后请重新扫码。"+
            "\n\n若仍超时，打开电脑端「连接助手」，填入上方与电脑同网段的手机地址定向放行。无需关闭防火墙。";
    }
    static void add(Set<String> ips,InetAddress address){
        String ip=address.getHostAddress();
        if(address instanceof Inet4Address&&!address.isLoopbackAddress()&&ip!=null&&Link.local(ip))ips.add(ip);
    }
}
