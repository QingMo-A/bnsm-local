extern alias game;
using game::USER_PACKET;
using System.Net.Sockets;
using System.Text.Json;
using System.Security.Cryptography;

namespace Bnsm.Server;

/// <summary>Isolated research only: real original wire protocol, durable saves and restart.</summary>
public static class InProcessResearchHost
{
    private static EmbeddedServer? active;
    private static readonly CancellationTokenSource lifetime=new();
    private static readonly List<string> checks=new();
    private static Action<string>? report;
    private static string root="",run="",save="";private static WireCodec? codec;
    public static int Heartbeats {get;private set;}
    private sealed record Snapshot(uint Uid,uint Gold,uint Cash,string Intro,uint[] Cards);
    private static void Check(bool ok,string description)
    {
        if(!ok)throw new InvalidDataException(description);checks.Add(description);report?.Invoke(description);
    }
    private static async Task<(ushort Command,byte[] Payload)> Ask(TcpClient client,ushort command,object message,bool encrypted)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await client.GetStream().WriteAsync(codec!.Encode(command,WireCodec.Serialize(message),encrypted),timeout.Token);
        var frame=await WireCodec.ReadFrame(client.GetStream(),timeout.Token)??throw new EndOfStreamException();var answer=codec.Decode(frame,encrypted);return (answer.Command,answer.Payload);
    }
    private static T Read<T>(byte[] payload)=>(T)WireCodec.Deserialize(typeof(T),payload)!;
    private static async Task<Snapshot> Session(bool mutate)
    {
        using var login=new TcpClient();await login.ConnectAsync("127.0.0.1",active!.LoginPort);
        var response=await Ask(login,(ushort)LoginServerCommand.LS_LOGIN_REQUEST,new LsLoginRequest{userID="inprocess-research",userPW="local",deviceToken="isolated",osType=(DeviceOSType)2},true);
        Check(response.Command==(ushort)LoginServerCommand.LS_LOGIN_OK,"encrypted login");
        response=await Ask(login,(ushort)LoginServerCommand.LS_GAME_START_REQUEST,new LsGameStartRequest{serverId=1,bAgreement=true},true);
        var account=Read<LsGameStartOk>(response.Payload);
        Check(response.Command==(ushort)LoginServerCommand.LS_GAME_START_OK&&account.gameServerAddress=="127.0.0.1"&&account.gameServerVirtualPort==active.GamePort,"local game endpoint and session");
        using var game=new TcpClient();await game.ConnectAsync("127.0.0.1",active.GamePort);
        var key=new SessionKeyInfo{uid=account.uid,loginSessionKey=account.loginSessionKey};
        async Task<byte[]> Game(GameServerCommand command,object message)
        {
            key.sequenceNo++;var answer=await Ask(game,(ushort)command,message,true);
            Check(((GameServerCommand)answer.Command).ToString()==command.ToString().Replace("_REQUEST","_OK"),command.ToString());return answer.Payload;
        }
        var info=Read<GsGetUserGameInfoOk>(await Game(GameServerCommand.GS_GET_USER_GAME_INFO_REQUEST,new GsGetUserGameInfoRequest{keyInfo=key}));
        var cards=Read<GsGetUserCardListOk>(await Game(GameServerCommand.GS_GET_USER_CARD_LIST_REQUEST,new GsGetUserCardListRquest{keyInfo=key}));
        Check(cards.userCardInfoList.Count==5&&cards.dataCount==cards.totalDataCount,"five original starter cards");
        if(mutate){await Game(GameServerCommand.GS_UPDATE_USER_INTRO_MESSAGE_REQUEST,new GsUpdateUserIntroMessageRequest{keyInfo=key,introMsg="inprocess-"+run});info=Read<GsGetUserGameInfoOk>(await Game(GameServerCommand.GS_GET_USER_GAME_INFO_REQUEST,new GsGetUserGameInfoRequest{keyInfo=key}));}
        Check(info.namecardInfo.introMsg=="inprocess-"+run,"saved profile readback");
        return new(account.uid,info.coinInfo.gold,info.coinInfo.cashPoint,info.namecardInfo.introMsg,cards.userCardInfoList.Select(c=>c.cardID).ToArray());
    }
    private static async Task DirectoryRoundTrip()
    {
        using var connection=new TcpClient();await connection.ConnectAsync("127.0.0.1",active!.DirectoryPort);
        var response=await Ask(connection,(ushort)DirServerCommand.DS_GET_SERVER_LIST_REQUEST,new DsGetServerListRequest{openId="inprocess-research"},false);
        var list=Read<DsGetServerListOk>(response.Payload);
        if(response.Command!=(ushort)DirServerCommand.DS_GET_SERVER_LIST_OK||list.info.loginServerAddress!="127.0.0.1"||list.info.loginServerVirtualPort!=active.LoginPort)throw new InvalidDataException("Directory round trip failed");
    }
    private static EmbeddedServer Start()=>new(root,save,new ServerEndpointOptions{DirectoryPort=0,LoginPort=0,GamePort=0});
    public static async Task<string> Run(string contentRoot,string workspace,Action<string> progress)
    {
        root=contentRoot;run=Guid.NewGuid().ToString("N");report=progress;checks.Clear();
        Directory.CreateDirectory(workspace);save=Path.Combine(workspace,"verification",run,"saves");
        try
        {
            Check(typeof(game::BscTable.CardData).Assembly.GetName().Name=="Bnsm.ServerGameModel","isolated server type identity");
            Check(game::BscTable.CryptTool.Encrypt(0)==0,"server encryption seed independent of client");
            codec=new(JsonSerializer.Deserialize<int[]>(File.ReadAllText(Path.Combine(root,"LocalServer/data/packet-keys.json")))!);
            progress("Loading real server catalog...");active=Start();await DirectoryRoundTrip();Check(true,"directory protocol round trip");
            var before=await Session(true);active.Checkpoint();await active.DisposeAsync();active=null;
            progress("Restarting embedded server with saved profile...");active=Start();var after=await Session(false);
            Check(before.Uid==after.Uid&&before.Gold==after.Gold&&before.Cash==after.Cash&&before.Cards.SequenceEqual(after.Cards),"server restart preserves account cards and wallet");
            Check(game::BscTable.CryptTool.Encrypt(0)==0,"server seed remains unchanged");
            Check(File.Exists(Path.Combine(save,"players.json")),"real private save file exists");
            var result=JsonSerializer.Serialize(new{passed=true,scope="Minimal Unity in-process server prototype; original encrypted login and persistence, no full Unity gameplay",runtime=Environment.Version.ToString(),is64Bit=Environment.Is64BitProcess,modelAssembly=typeof(game::BscTable.CardData).Assembly.GetName().Name,run,saveDirectory=save,ports=new[]{active.DirectoryPort,active.LoginPort,active.GamePort},checks,before,after,normalSaveUsed=false,unityGameplayVerified=false});
            File.WriteAllText(Path.Combine(workspace,"result.json"),result);_=Task.Run(()=>Heartbeat(workspace));progress("PASS: embedded server is still running");return result;
        }
        catch(Exception error){var result=JsonSerializer.Serialize(new{passed=false,error=error.ToString(),checks,normalSaveUsed=false});File.WriteAllText(Path.Combine(workspace,"result.json"),result);throw;}
    }
    private static async Task Heartbeat(string workspace)
    {
        try{while(!lifetime.IsCancellationRequested){await DirectoryRoundTrip();Heartbeats++;File.WriteAllText(Path.Combine(workspace,"heartbeat.json"),JsonSerializer.Serialize(new{count=Heartbeats,utc=DateTime.UtcNow,ready=true}));await Task.Delay(2000,lifetime.Token);}}
        catch(OperationCanceledException){}catch(Exception error){File.WriteAllText(Path.Combine(workspace,"heartbeat-error.txt"),error.ToString());}
    }
    public static async Task Stop(){lifetime.Cancel();if(active!=null){active.Checkpoint();await active.DisposeAsync();active=null;}}
}
