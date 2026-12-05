package local.bnsm.bridge;
import android.app.Service;
import android.content.Intent;
import android.os.*;
import java.io.*;

/** Native fixture only: mimics the game's lease and task-removal callback. */
public final class GameLeaseService extends Service {
    public void onCreate(){super.onCreate();
        if(!SaveBridge.acquireGame(this))throw new IllegalStateException("fixture lease unavailable");
        try{File a=new File(getExternalFilesDir(null),"Diagnostics/client.log"),b=new File(getFilesDir(),"EmbeddedServer/Diagnostics/server.log");
            a.getParentFile().mkdirs();b.getParentFile().mkdirs();try(FileWriter out=new FileWriter(a)){out.write("2026-11-07T00:00:00Z native client fixture\n");}try(FileWriter out=new FileWriter(b)){out.write("2026-11-07T00:00:01Z native server fixture\n");}
        }catch(IOException e){throw new RuntimeException(e);}
        SaveBridge.registerGameCallbacks(this,()->new Thread(()->{try{
            try(FileOutputStream out=new FileOutputStream(new File(getFilesDir(),"task-exit-saved.txt"))){out.write("saved-before-release".getBytes(java.nio.charset.StandardCharsets.UTF_8));out.getFD().sync();}
            SaveBridge.finishTaskExit();
        }catch(Exception e){SaveBridge.taskExitFailed(e.toString());}}).start());
    }
    public int onStartCommand(Intent i,int flags,int id){return START_NOT_STICKY;}
    public IBinder onBind(Intent i){return new Messenger(new Handler(Looper.getMainLooper(),message->{
        if(message.what==2)SaveBridge.taskRemoved(this);return true;
    })).getBinder();}
    public void onDestroy(){SaveBridge.releaseGame();super.onDestroy();}
}
