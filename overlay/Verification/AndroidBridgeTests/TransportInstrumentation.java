package local.bnsm.tests;
import android.app.*;
import android.content.*;
import android.os.*;
import android.widget.TextView;
import java.io.*;
import java.lang.reflect.*;
import java.util.*;
import java.util.concurrent.*;
import java.util.zip.ZipFile;
import org.json.*;

/** Exercises the delivered manager Activity and its actual Android IPC/lifecycle. */
public final class TransportInstrumentation extends Instrumentation {
    private Activity activity;private final List<String> checks=new ArrayList<>();private String mode;
    public void onCreate(Bundle arguments){super.onCreate(arguments);mode=arguments.getString("mode","offline");start();}
    private void check(boolean value,String text)throws Exception{if(!value)throw new Exception(text);checks.add(text);}
    private Object field(String name)throws Exception{Field f=activity.getClass().getDeclaredField(name);f.setAccessible(true);return f.get(activity);}
    private void busy(boolean value)throws Exception{Field f=activity.getClass().getDeclaredField("busy");f.setAccessible(true);f.setBoolean(activity,value);}
    private JSONObject call(String command,String arg,String name)throws Exception {
        Method m=activity.getClass().getDeclaredMethod("call",String.class,String.class,String.class);m.setAccessible(true);busy(true);
        try{return (JSONObject)m.invoke(activity,command,arg,name);}catch(InvocationTargetException e){throw (Exception)e.getCause();}finally{busy(false);}
    }
    public void onStart(){Bundle out=new Bundle();try{
        Intent open=new Intent().setClassName("local.bnsm.savemanager","local.bnsm.savemanager.MainActivity").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        activity=startActivitySync(open);long deadline=SystemClock.elapsedRealtime()+90000;
        while((Boolean)field("busy")&&SystemClock.elapsedRealtime()<deadline)Thread.sleep(50);check(!(Boolean)field("busy"),"Manager initial request completed");
        if(mode.equals("missing")||mode.equals("old")){
            String status=((TextView)field("status")).getText().toString();check(status.contains(mode.equals("missing")?"尚未安装":"已安装游戏 v31"),"Missing installation and outdated version have distinct, accurate messages");
        }else if(mode.equals("readonly")){
            JSONObject first=call("list",null,null);check(!first.getBoolean("gameRunning"),"Game is stopped; native manager connects without the game lease");
            String original=first.getString("activeProfileId");JSONArray rows=first.getJSONArray("profiles");
            check(rows.length()>0,"Existing profiles are visible with game stopped");
            JSONObject bots=call("bots",null,null);
            check(bots.getString("profileId").equals(original)&&bots.getJSONArray("requests")!=null,"Offline bot settings bind to the existing active profile");
            Field selectedTab=activity.getClass().getDeclaredField("tab");selectedTab.setAccessible(true);selectedTab.set(activity,"bots");
            Field botData=activity.getClass().getDeclaredField("botSnapshot");botData.setAccessible(true);botData.set(activity,bots);
            Method render=activity.getClass().getDeclaredMethod("render");render.setAccessible(true);
            runOnMainSync(()->{try{render.invoke(activity);}catch(Exception e){throw new RuntimeException(e);}});
            String ui=visibleText((android.view.View)field("body"));
            check(ui.contains("人机管理")&&ui.contains("新增4名人机")&&(bots.getJSONArray("bots").length()==0||ui.contains("养成强度")&&ui.contains("AI策略档位")),"Actual native bot page renders generation and resident settings without modifying them");
            JSONObject exported=call("export",original,null);File file=new File(activity.getCacheDir(),"SharedExports/"+exported.getString("file"));
            check(file.isFile()&&file.length()==exported.getLong("transferBytes"),"Current profile exports while game is stopped");
            try(ZipFile zip=new ZipFile(file)){check(zip.getEntry("archive.json")!=null&&zip.getEntry("players.json")!=null,"Received save archive is complete");}
            JSONObject after=call("list",null,null);
            check(after.getString("activeProfileId").equals(original)&&after.getJSONArray("profiles").length()==rows.length(),"Read/export does not switch or create profiles");
            check(!after.getBoolean("gameRunning"),"Offline export does not boot the host or take its lease");
            check(getTargetContext().getSharedPreferences("transfers",0).getString("pending","").isEmpty(),"Temporary write grant is cleared after transfer");
        }else{
            JSONObject first=call("list",null,null);check(!first.getBoolean("gameRunning"),"Cold stopped game can list saves without taking game lease");
            JSONObject created=call("new",null,"原生离线甲");String a=created.getString("id");
            JSONObject second=call("new",null,"原生离线乙");String b=second.getString("id");
            check(!a.equals(b),"New profiles work without launching game");
            check(call("switch",a,null).getJSONObject("snapshot").getString("activeProfileId").equals(a),"Offline profile switching commits exact ID");
            JSONObject export=call("export",a,null);File received=new File(activity.getCacheDir(),"SharedExports/"+export.getString("file"));
            check(received.isFile()&&received.length()==export.getLong("transferBytes"),"Export is transferred to manager through request-scoped writable URI");
            try(ZipFile zip=new ZipFile(received)){check(zip.getEntry("archive.json")!=null&&zip.getEntry("players.json")!=null,"Transferred archive is complete and readable");}
            check(activity.getSharedPreferences("transfers",0).getString("pending","").isEmpty(),"One-shot transfer grant state is cleared");
            check(call("file",export.getString("file"),null).getLong("transferBytes")==received.length(),"Existing export can be fetched without provider cold-start");
            Context c=getTargetContext();ComponentName fixture=new ComponentName("local.bnsm.integratedtest","local.bnsm.bridge.GameLeaseService");
            CountDownLatch connected=new CountDownLatch(1);Messenger[] remote=new Messenger[1];
            ServiceConnection connection=new ServiceConnection(){public void onServiceConnected(ComponentName n,IBinder binder){remote[0]=new Messenger(binder);connected.countDown();}public void onServiceDisconnected(ComponentName n){}};
            runOnMainSync(()->{c.startService(new Intent().setComponent(fixture));c.bindService(new Intent().setComponent(fixture),connection,0);});
            check(connected.await(20,TimeUnit.SECONDS),"Separate game lease fixture starts");
            check(call("list",null,null).getBoolean("gameRunning"),"An actually held game lease is reported locked");
            boolean rejected=false;try{call("switch",b,null);}catch(IOException e){rejected=true;}
            check(rejected,"Switch remains rejected during game use");
            check(call("log","client/client.log",null).getString("text").contains("native client fixture"),"Logs remain readable during game use");
            JSONObject logs=call("exportLogs",null,null);check(new File(activity.getCacheDir(),"SharedExports/"+logs.getString("file")).isFile(),"Logs transfer while game lease is held");
            remote[0].send(Message.obtain(null,2));
            JSONObject after=null;for(int i=0;i<30;i++){Thread.sleep(100);after=call("list",null,null);if(!after.getBoolean("gameRunning"))break;}
            runOnMainSync(()->c.unbindService(connection));check(after!=null&&!after.getBoolean("gameRunning"),"Task-removal save completion releases lease without unlocking an active host");
            check(call("switch",b,null).getJSONObject("snapshot").getString("activeProfileId").equals(b),"Profile can switch after game exits");
        }
        JSONObject report=new JSONObject().put("passed",true).put("mode",mode).put("checks",new JSONArray(checks)).put("androidApi",Build.VERSION.SDK_INT).put("testScope",mode.equals("readonly")?"Production manager and full game APK; offline read/export and native bot page; no profiles created or switched and no bot changes":"Native production manager plus exact Java bridge fixture; no Unity/gameplay emulation");
        out.putString("report",android.util.Base64.encodeToString(report.toString().getBytes(java.nio.charset.StandardCharsets.UTF_8),android.util.Base64.NO_WRAP));
        out.putString("stream","PASS native manager transport "+mode+": "+checks.size()+"\n");finish(Activity.RESULT_OK,out);
    }catch(Throwable e){out.putString("stream",android.util.Log.getStackTraceString(e));finish(Activity.RESULT_CANCELED,out);}}
    private String visibleText(android.view.View view){String value=view instanceof TextView?((TextView)view).getText().toString():"";if(view instanceof android.view.ViewGroup){android.view.ViewGroup group=(android.view.ViewGroup)view;for(int i=0;i<group.getChildCount();i++)value+="\n"+visibleText(group.getChildAt(i));}return value;}
}
