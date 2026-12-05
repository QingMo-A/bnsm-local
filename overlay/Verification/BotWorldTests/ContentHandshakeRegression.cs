using System.Net.Sockets;
using System.Text.Json;

internal static class ContentHandshakeRegression
{
    internal static async Task Run(string root, string output)
    {
        const string profile = """
            {"Version":1,"Mods":[{"Id":"test.hong","Version":2,"Requires":"qingmo.hong","RequiresVersion":1,"Patches":[{"CardId":1900040001,"FirstSkillDamagePercent":110}]}]}
            """;
        int checks=0;
        void Check(bool passed,string detail){
            if(!passed)throw new InvalidOperationException(detail);
            Console.WriteLine("PASS "+detail);
            checks++;
        }
        foreach(string invalid in new[] {profile.Replace("\"Version\":1","\"Version\":1,\"Version\":1"),
            profile.Replace("\"Patches\"","\"Unsupported\":true,\"Patches\"")})
        {
            try { LocalContentPackages.ParseSelection(invalid); throw new Exception("Invalid configuration parsed"); }
            catch(InvalidDataException){Check(true,"Strict parser rejects duplicate or unknown file fields");}
        }
        LocalContentPackages.UseRuntimeSelection(profile);
        var codec=new WireCodec(JsonSerializer.Deserialize<int[]>(File.ReadAllText(Path.Combine(root,"LocalServer/data/packet-keys.json")))!);
        await using var server=new LocalRuntime(root,output,endpoints:new(){DirectoryPort=0,LoginPort=0,GamePort=0,RequireContentHandshake=true});
        using var tcp=new TcpClient();
        await tcp.ConnectAsync("127.0.0.1",server.LoginPort);
        var stream=tcp.GetStream();
        async Task<T> Send<T>(LoginServerCommand command,object message,LoginServerCommand expected)
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await stream.WriteAsync(codec.Encode((ushort)command,WireCodec.Serialize(message),true),deadline.Token);
            var reply=codec.Decode((await WireCodec.ReadFrame(stream,deadline.Token))!,true);
            Check(reply.Command==(ushort)expected,command+" → "+expected);
            return (T)WireCodec.Deserialize(typeof(T),reply.Payload)!;
        }
        var login=new LsLoginRequest{userID="mod-handshake-fixture",userPW="local"};
        var start=new LsGameStartRequest{serverId=1,bAgreement=true};
        var denied=await Send<FailPacket>(LoginServerCommand.LS_LOGIN_REQUEST,login,LoginServerCommand.LS_LOGIN_FAIL);
        Check(denied.message==LocalContentHandshake.Missing&&server.Store.All().All(p=>p.Account!=login.userID),"Missing handshake never touches this account");
        await Send<FailPacket>(LoginServerCommand.LS_CREATE_ACCOUNT_REQUEST,
            new LsCreateAccountRequest{userID=login.userID,userPW=login.userPW},LoginServerCommand.LS_CREATE_ACCOUNT_FAIL);
        await Send<FailPacket>(LoginServerCommand.LS_GAME_START_REQUEST,start,LoginServerCommand.LS_GAME_START_FAIL);
        var old=await Send<FailPacket>(LoginServerCommand.LS_VERSION_CHECK_REQUEST,new LsVersionCheckRequest{checkVersion=37},LoginServerCommand.LS_VERSION_CHECK_FAIL);
        Check(old.message==LocalContentHandshake.Missing,"Unmodified client receives update instruction");

        async Task Deny(Action<LocalContentHandshake.Request> change,string reason)
        {
            var report=LocalContentPackages.VersionReport();
            change(report);
            var failure=await Send<FailPacket>(LoginServerCommand.LS_VERSION_CHECK_REQUEST,report,LoginServerCommand.LS_VERSION_CHECK_FAIL);
            Check(failure.message.Contains(reason),reason);
        }
        await Deny(report=>report.Mods.Clear(),"缺少：test.hong");
        await Deny(report=>report.Mods[0].Version++,"版本不同：test.hong");
        await Deny(report=>report.Mods[0].Hash=new string('0',64),"内容不同：test.hong");
        await Deny(report=>report.Mods.Add(new(){Id="test.extra",Version=1,Hash=new string('1',64)}),"多启用：test.extra");
        await Deny(report=>report.Mods.Add(report.Mods[0]),"客户端模组清单无效");
        await Deny(report=>report.BaseHash=new string('0',64),"基础玩法内容版本不一致");
        await Deny(report=>report.ModProtocol++,"联机协议版本不一致");
        var matching=LocalContentPackages.VersionReport();
        var ack=await Send<LocalContentHandshake.Accepted>(LoginServerCommand.LS_VERSION_CHECK_REQUEST,matching,LoginServerCommand.LS_VERSION_CHECK_OK);
        Check(ack.ModProtocol==LocalContentHandshake.Protocol&&ack.SelectionHash==LocalContentHandshake.SelectionHash(matching),"Acknowledgement binds the exact active configuration");
        await Send<LsLoginOk>(LoginServerCommand.LS_LOGIN_REQUEST,login,LoginServerCommand.LS_LOGIN_OK);
        var session=await Send<LsGameStartOk>(LoginServerCommand.LS_GAME_START_REQUEST,start,LoginServerCommand.LS_GAME_START_OK);
        Check(!string.IsNullOrEmpty(session.loginSessionKey),"Matching client receives a gameplay session");
        await Deny(report=>report.Mods.Clear(),"缺少：test.hong");
        await Send<FailPacket>(LoginServerCommand.LS_GAME_START_REQUEST,start,LoginServerCommand.LS_GAME_START_FAIL);
        Console.WriteLine("MOD_HANDSHAKE_PASSED "+checks);
    }
}
