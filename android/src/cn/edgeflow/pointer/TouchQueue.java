package cn.edgeflow.pointer;

import java.util.ArrayDeque;

// One in-flight Android gesture at a time. Motion updates a press but cannot rewrite its release.
final class TouchQueue {
    static final int HOLD_MS=350;
    static final int TOUCH=0, WHEEL=1, BACK=2;
    static final class Stroke {
        final int kind,ms,steps;
        final float sx,sy,tx,ty;
        final boolean continuing,more;
        Stroke(int k,float x,float y,float u,float v,int time,boolean mid,boolean open,int n){
            kind=k;sx=x;sy=y;tx=u;ty=v;ms=time;continuing=mid;more=open;steps=n;
        }
    }
    private static final class Action {
        float x,y,ox,oy,px,py;
        final int kind;
        int steps;
        final long start;
        boolean moved,started,released;
        Action(int k,float u,float v,long t){kind=k;x=ox=px=u;y=oy=py=v;start=t;}
    }
    private final ArrayDeque<Action> queue=new ArrayDeque<>();
    private Action down;
    float slop=10;
    void clear(){queue.clear();down=null;}
    void press(float x,float y,long t){
        if(down!=null||queue.size()>=8)return;
        down=new Action(TOUCH,x,y,t);queue.addLast(down);
    }
    // A hardware click arrives as a single, finite tap, even after a network stall.
    void tap(float x,float y,long t){
        if(down!=null||queue.size()>=8)return;
        Action a=new Action(TOUCH,x,y,t);a.released=true;queue.addLast(a);
    }
    void commit(){if(down!=null)down.moved=true;}
    void move(float x,float y){
        if(down==null)return;
        float dx=x-down.ox,dy=y-down.oy;
        if(dx*dx+dy*dy>=slop*slop)down.moved=true;
        if(down.moved){down.x=x;down.y=y;}
    }
    void release(float x,float y){
        if(down==null)return;
        move(x,y);down.released=true;down=null;
    }
    void back(long t){
        if(down==null&&queue.size()<8)queue.addLast(new Action(BACK,0,0,t));
    }
    void scroll(float x,float y,int delta,long t){
        if(down!=null||delta==0)return;
        Action last=queue.peekLast();
        if(last==null||last.kind!=WHEEL){
            if(queue.size()>=8)return;
            last=new Action(WHEEL,x,y,t);queue.addLast(last);
        }
        int n=Math.max(1,Math.abs(delta)/120)*(delta>0?1:-1);
        last.steps=Math.min(5,Math.max(-5,last.steps+n));
        last.x=x;last.y=y;
        if(last.steps==0)queue.removeLast();
    }
    Stroke poll(long now){
        while(!queue.isEmpty()){
            Action a=queue.peekFirst();
            if(!a.started&&a!=down&&now-a.start>550){queue.removeFirst();continue;}
            if(a.kind!=TOUCH){
                queue.removeFirst();
                return new Stroke(a.kind,a.x,a.y,a.x,a.y,0,false,false,a.steps);
            }
            if(!a.started&&!a.released&&!a.moved&&now-a.start<HOLD_MS)return null;
            int duration=a.started?(a.released?12:20):(!a.released?20:a.moved?65:28);
            Stroke s=new Stroke(TOUCH,a.px,a.py,a.x,a.y,duration,a.started,!a.released,0);
            a.px=a.x;a.py=a.y;a.started=true;
            if(a.released)queue.removeFirst();
            return s;
        }
        return null;
    }
}
