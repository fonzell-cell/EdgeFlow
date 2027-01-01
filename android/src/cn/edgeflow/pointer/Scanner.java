package cn.edgeflow.pointer;

import android.app.Activity;
import android.content.Intent;
import android.graphics.*;
import android.hardware.Camera;
import android.os.Bundle;
import android.view.*;
import android.widget.*;
import com.google.zxing.*;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

@SuppressWarnings("deprecation")
public final class Scanner extends Activity implements TextureView.SurfaceTextureListener {
    private TextureView preview;
    private Camera camera;
    private boolean live;
    private final AtomicBoolean busy=new AtomicBoolean();
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    @Override protected void onCreate(Bundle b){
        super.onCreate(b);
        FrameLayout root=new FrameLayout(this);root.setBackgroundColor(0xff112d28);
        preview=new TextureView(this);preview.setSurfaceTextureListener(this);
        root.addView(preview,new FrameLayout.LayoutParams(-1,-1));
        TextView text=new TextView(this);text.setText("对准电脑上的越界二维码");text.setGravity(Gravity.CENTER);
        text.setTextColor(Color.WHITE);text.setTextSize(18);text.setPadding(20,100,20,44);text.setBackgroundColor(0xcc112d28);
        root.addView(text,new FrameLayout.LayoutParams(-1,-2,Gravity.TOP));
        Button close=new Button(this);close.setText("取消扫码");close.setOnClickListener(v->finish());
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(-2,-2,Gravity.BOTTOM|Gravity.CENTER_HORIZONTAL);
        lp.bottomMargin=(int)(56*getResources().getDisplayMetrics().density);root.addView(close,lp);
        setContentView(root);
    }
    @Override protected void onResume(){
        super.onResume();live=true;
        if(preview.isAvailable())open(preview.getSurfaceTexture());
    }
    @Override protected void onPause(){live=false;release();super.onPause();}
    @Override protected void onDestroy(){worker.shutdownNow();super.onDestroy();}
    public void onSurfaceTextureAvailable(SurfaceTexture t,int w,int h){open(t);}
    public void onSurfaceTextureSizeChanged(SurfaceTexture t,int w,int h){}
    public void onSurfaceTextureUpdated(SurfaceTexture t){}
    public boolean onSurfaceTextureDestroyed(SurfaceTexture t){release();return true;}
    void release(){
        Camera c=camera;camera=null;
        if(c!=null){try{c.setPreviewCallback(null);c.stopPreview();}catch(RuntimeException ignored){}c.release();}
    }
    void open(SurfaceTexture t){
        if(camera!=null||!live)return;
        try{
            Camera.CameraInfo info=new Camera.CameraInfo();
            int index=0;
            for(;index<Camera.getNumberOfCameras();index++){
                Camera.getCameraInfo(index,info);if(info.facing==Camera.CameraInfo.CAMERA_FACING_BACK)break;
            }
            Camera c=camera=Camera.open(index);
            Camera.Parameters params=c.getParameters();
            Camera.Size choice=null;
            for(Camera.Size s:params.getSupportedPreviewSizes())
                if(choice==null || Math.abs(s.width-1280)<Math.abs(choice.width-1280))choice=s;
            params.setPreviewSize(choice.width,choice.height);
            params.setPreviewFormat(ImageFormat.NV21);
            if(params.getSupportedFocusModes().contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                params.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            c.setParameters(params);
            int degrees=(info.orientation-getWindowManager().getDefaultDisplay().getRotation()*90+360)%360;
            c.setDisplayOrientation(degrees);c.setPreviewTexture(t);
            final int w=choice.width,h=choice.height;
            float ratio=degrees%180==0?(float)w/h:(float)h/w;
            float actual=(float)preview.getWidth()/Math.max(1,preview.getHeight());
            Matrix m=new Matrix();m.setScale(Math.max(1,ratio/actual),Math.max(1,actual/ratio),preview.getWidth()/2f,preview.getHeight()/2f);
            preview.setTransform(m);
            c.setPreviewCallback((data,cam)->{
                if(data==null||camera!=cam||worker.isShutdown()||!busy.compareAndSet(false,true))return;
                worker.execute(()->{
                    try{
                        LuminanceSource src=new PlanarYUVLuminanceSource(data,w,h,0,0,w,h,false);
                        String code=new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(src))).getText();
                        if(code.startsWith("EF1|")&&code.length()<180)runOnUiThread(()->{
                            if(live){live=false;setResult(RESULT_OK,new Intent().putExtra("qr",code));finish();}
                        });
                    }catch(Exception ignored){}finally{busy.set(false);}
                });
            });
            c.startPreview();
        }catch(Exception e){
            release();Toast.makeText(this,"无法使用相机，请使用手动配对",Toast.LENGTH_LONG).show();finish();
        }
    }
}
