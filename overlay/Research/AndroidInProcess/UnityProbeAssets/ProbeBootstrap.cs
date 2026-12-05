using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Bnsm.Server;
using UnityEngine;
using UnityEngine.Networking;

public sealed class ProbeBootstrap:MonoBehaviour
{
    private string workspace,progress="Preparing embedded server...";private Task<string> task;
    private int mainThread,workerThread,pid;private BscTable.FLOAT clientFloat;private bool finished;
    [Serializable]private sealed class Evidence{public bool passed,clientSeedIndependent,is64Bit,unityGameplayVerified,normalSaveUsed;public int processId,unityMainThread,serverWorkerThread;public string runtime,serverAssembly,error;}
    private IEnumerator Start()
    {
        mainThread=Thread.CurrentThread.ManagedThreadId;workspace=Path.Combine(Application.persistentDataPath,"Research");Directory.CreateDirectory(workspace);
        using(var os=new AndroidJavaClass("android.os.Process"))pid=os.CallStatic<int>("myPid");
        using(var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))using(var activity=player.GetStatic<AndroidJavaObject>("currentActivity"))using(var native=new AndroidJavaClass("local.bnsm.inprocessprobe.ProbePanel"))native.CallStatic("install",activity);
        BscTable.CryptTool.SetSeed(73);clientFloat=BscTable.CryptTool.Encrypt(127.25f);
        using(var request=UnityWebRequest.Get(Application.streamingAssetsPath+"/server-content.zip"))
        {
            yield return request.SendWebRequest();
            if(!string.IsNullOrEmpty(request.error)){Fail(new IOException(request.error));yield break;}
            byte[] archive=request.downloadHandler.data;
            task=Task.Run(async()=>{
                workerThread=Thread.CurrentThread.ManagedThreadId;string content=Extract(archive,Path.Combine(workspace,"Content"));
                return await InProcessResearchHost.Run(content,workspace,s=>{progress=s;File.AppendAllText(Path.Combine(workspace,"progress.log"),DateTime.UtcNow.ToString("O")+" "+s+"\n");});
            });
        }
    }
    private static string Extract(byte[] bytes,string parent)
    {
        string sha;using(var hash=SHA256.Create())sha=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
        string target=Path.GetFullPath(Path.Combine(parent,sha));Directory.CreateDirectory(target);
        if(File.Exists(Path.Combine(target,"ready")))return target;
        using(var archive=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read))foreach(var entry in archive.Entries)
        {
            string path=Path.GetFullPath(Path.Combine(target,entry.FullName));
            if(!path.StartsWith(target+Path.DirectorySeparatorChar,StringComparison.Ordinal)||entry.Length>32*1024*1024)throw new IOException("Invalid catalog archive entry");
            if(entry.FullName.EndsWith("/")){Directory.CreateDirectory(path);continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(path));entry.ExtractToFile(path,true);
        }
        File.WriteAllText(Path.Combine(target,"ready"),sha);return target;
    }
    private float nextUi;
    private void Update()
    {
        if(task!=null&&task.IsCompleted&&!finished)
        {
            finished=true;
            if(task.IsFaulted)Fail(task.Exception.GetBaseException());
            else{
                bool isolated=BscTable.CryptTool.Decrypt(clientFloat)==127.25f&&BscTable.CryptTool.Encrypt(0)==73;
                var evidence=new Evidence{passed=isolated&&mainThread!=workerThread,clientSeedIndependent=isolated,is64Bit=IntPtr.Size==8,processId=pid,unityMainThread=mainThread,serverWorkerThread=workerThread,runtime=Environment.Version.ToString(),serverAssembly=typeof(InProcessResearchHost).Assembly.GetName().Name};
                File.WriteAllText(Path.Combine(workspace,"unity-evidence.json"),JsonUtility.ToJson(evidence,true));
            }
        }
        if(Time.unscaledTime>=nextUi){nextUi=Time.unscaledTime+1;using(var native=new AndroidJavaClass("local.bnsm.inprocessprobe.ProbePanel"))native.CallStatic("status",progress+"\nPID: "+pid+"\nProtocol heartbeats: "+InProcessResearchHost.Heartbeats+"\nClient float state: "+BscTable.CryptTool.Decrypt(clientFloat));}
    }
    private void Fail(Exception error){progress="FAILED: "+error;File.WriteAllText(Path.Combine(workspace,"unity-evidence.json"),JsonUtility.ToJson(new Evidence{passed=false,error=error.ToString(),processId=pid},true));Debug.LogException(error);}
    private void OnApplicationPause(bool paused){if(workspace!=null)File.AppendAllText(Path.Combine(workspace,"lifecycle.log"),DateTime.UtcNow.ToString("O")+" paused="+paused+" pid="+pid+"\n");}
    public async void StopServer(string unused){try{await InProcessResearchHost.Stop();progress="Stopped after saving research profile";}catch(Exception error){Fail(error);}}
    private void OnApplicationQuit(){try{InProcessResearchHost.Stop().GetAwaiter().GetResult();}catch(Exception error){Debug.LogException(error);}}
}
