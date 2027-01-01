package cn.edgeflow.pointer;

import java.util.Locale;

final class WindowPolicy {
    static boolean blocked(String name,String type){
        String pkg=name.toLowerCase(Locale.ROOT);
        String cls=type.toLowerCase(Locale.ROOT);
        boolean shade=cls.contains("notificationshade")||cls.contains("notificationpanel")||cls.contains("statusbar");
        return (pkg.equals("android")&&!shade)||pkg.endsWith(".settings")||
            cls.contains("keyguard")||cls.contains("biometric")||cls.contains("authcontainer")||
            cls.contains("grantpermissions")||cls.contains("mediaprojection")||cls.contains("globalactions")||
            pkg.contains("permissioncontroller")||pkg.contains("packageinstaller")||pkg.contains("keyguard")||
            pkg.contains("securitycenter")||pkg.contains("systemmanager");
    }
}
