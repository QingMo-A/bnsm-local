package local.bnsm.inprocessprobe;
import android.app.*;
import android.content.*;
import android.os.*;
import android.view.*;
import android.widget.*;

public final class ProbePanel {
    private static Activity owner;private static TextView text;
    public static void install(Activity activity){owner=activity;activity.runOnUiThread(()->{
        LinearLayout box=new LinearLayout(activity);box.setOrientation(LinearLayout.VERTICAL);box.setPadding(30,20,30,20);box.setBackgroundColor(0xee17222c);
        TextView title=new TextView(activity);title.setText("单 APK / 同进程内置服 · 研究原型");title.setTextColor(0xff38d8f4);title.setTextSize(22);box.addView(title);
        text=new TextView(activity);text.setTextColor(0xffeeeeee);text.setTextSize(15);text.setText("准备启动…");text.setTextIsSelectable(true);box.addView(text);
        Button stop=new Button(activity);stop.setText("保存并停止测试服务端");box.addView(stop);stop.setOnClickListener(v->{com.unity3d.player.UnityPlayer.UnitySendMessage("ProbeRoot","StopServer","");activity.stopService(new Intent(activity,ProbeService.class));});
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT,ViewGroup.LayoutParams.WRAP_CONTENT,Gravity.TOP);lp.setMargins(25,35,25,0);activity.addContentView(box,lp);
        activity.startForegroundService(new Intent(activity,ProbeService.class));
    });}
    public static void status(String status){if(owner!=null)owner.runOnUiThread(()->{if(text!=null)text.setText(status);});}
    public static final class ProbeService extends Service {
        public void onCreate(){super.onCreate();NotificationManager manager=(NotificationManager)getSystemService(NOTIFICATION_SERVICE);manager.createNotificationChannel(new NotificationChannel("research","内置服研究测试",NotificationManager.IMPORTANCE_LOW));
            Notification n=new Notification.Builder(this,"research").setContentTitle("剑灵内置服研究原型").setContentText("Unity 与本地服在同一进程运行；测试完成后可在应用内停止").setSmallIcon(android.R.drawable.ic_dialog_info).setOngoing(true).build();startForeground(12345,n);}
        public int onStartCommand(Intent intent,int flags,int id){return START_NOT_STICKY;}
        public IBinder onBind(Intent intent){return null;}
    }
}
