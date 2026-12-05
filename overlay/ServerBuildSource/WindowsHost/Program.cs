string? Argument(string name)
{
    int index=Array.IndexOf(args,name);return index<0?null:index+1<args.Length?args[index+1]:throw new ArgumentException("Missing "+name);
}
int Port(string name,int fallback)
{
    string? value=Argument(name);return value==null?fallback:int.TryParse(value,out int port)&&port is >=0 and <=65535?port:throw new ArgumentException("Invalid "+name);
}
System.Net.IPAddress Address(string name,System.Net.IPAddress fallback)
{
    string? value=Argument(name);
    return value==null?fallback:System.Net.IPAddress.TryParse(value,out var address)&&address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork
        ?address:throw new ArgumentException(name+" 必须是 IPv4 地址。");
}
string ContentRoot()
{
    if(Argument("--content-root") is string supplied)return Path.GetFullPath(supplied);
    for(var folder=new DirectoryInfo(AppContext.BaseDirectory);folder!=null;folder=folder.Parent)
        if(File.Exists(Path.Combine(folder.FullName,"LocalServer/data/packet-keys.json")))return folder.FullName;
    throw new DirectoryNotFoundException("找不到 LocalServer/data 原始游戏表");
}
#if BNSM_DEDICATED_RELEASE
bool dedicated = true;
#else
bool dedicated = args.Contains("--dedicated");
#endif
string storageRoot=Argument("--save-root")??(dedicated ? Path.Combine(ContentRoot(),"ServerData") : SaveWorkspace.DefaultRoot);
if (Argument("--mod-command") is string modCommand)
{
    try
    {
        var workspace = new SaveWorkspace(storageRoot);
        var result = workspace.ManageMods(modCommand != "list",
            () => ContentModWorkspace.Execute(workspace.Root, modCommand, Argument("--mod-id"), Argument("--mod-file")));
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
    }
    catch (Exception error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 2; }
    return;
}
// Manager commands keep machine-readable stdout and never compete with the live host's log file.
if(args.Contains("--save-command")&&SaveWorkspace.TryCommand(args,Path.Combine(ContentRoot(),"LocalServer/saves")))return;
await using var diagnostics=Bnsm.Server.ServerDiagnostics.Begin(Argument("--log-directory")??Path.Combine(Argument("--save-directory")??storageRoot,"logs"));
try {
string root=ContentRoot();
bool external=args.Contains("--external");
var listen=Address("--listen-address",System.Net.IPAddress.Loopback);
var advertised=Address("--advertised-address",System.Net.IPAddress.Loopback);
if (!System.Net.IPAddress.IsLoopback(listen) && System.Net.IPAddress.IsLoopback(advertised))
    throw new ArgumentException("对外监听时请用 --advertised-address 设置客户端可连接的 IPv4 地址。");
string? selection = Argument("--mod-config") is string config
    ? LocalContentPackages.ReadConfiguration(Path.GetFullPath(config), required:true) : ContentModWorkspace.ReadSelection(storageRoot);
LocalDataMods.UseRoot(storageRoot);
LocalContentPackages.UseRuntimeSelection(selection);
string contentSelection = ContentModWorkspace.RuntimeSelection();
var workspace=new SaveWorkspace(storageRoot);
var profile=Argument("--save-directory")==null?workspace.Open(Argument("--legacy-save-directory")??Path.Combine(root,"LocalServer/saves")):default;
using var lease=profile.Lease;
string saves=Argument("--save-directory")??profile.Directory;
using var tls = Argument("--tls-certificate") is string certificate
    ? new DedicatedTls(certificate, Argument("--tls-password-file")) : null;
if (tls != null && !dedicated) throw new ArgumentException("TLS 外服入口仅在独立服务端启用。");
if (dedicated && tls == null && !System.Net.IPAddress.IsLoopback(listen) && !args.Contains("--allow-legacy-lan"))
    throw new InvalidOperationException("此地址需要 TLS 证书。只在可信局域网兼容旧客户端时使用 --allow-legacy-lan。");
string secureMarker = Path.Combine(storageRoot, "secure-external");
if (dedicated && tls == null && File.Exists(secureMarker))
    throw new InvalidOperationException("此独立服已经启用安全连接，请恢复其 TLS 证书配置。");
if (tls != null) Console.WriteLine("外服证书 SHA-256 " + tls.Fingerprint);
var endpoints = new Bnsm.Server.ServerEndpointOptions {
    ListenAddress=listen, AdvertisedAddress=advertised, RequireContentHandshake=external, Dedicated=dedicated,
    DirectoryPort=Port("--directory-port",10101), LoginPort=Port("--login-port",10102), GamePort=Port("--game-port",10103),
    AdvertisedLoginPort=Argument("--advertised-login-port") == null ? null : Port("--advertised-login-port",0),
    AdvertisedGamePort=Argument("--advertised-game-port") == null ? null : Port("--advertised-game-port",0),
    AuthenticateTransport=tls == null ? null : tls.Accept
};
await using var runtime=new LocalRuntime(root,saves,endpoints:endpoints);
if (tls != null && !File.Exists(secureMarker)) File.WriteAllText(secureMarker, "1");
var builder=WebApplication.CreateSlimBuilder(args);builder.WebHost.UseUrls("http://127.0.0.1:"+Port("--debug-port",58601));
var app=builder.Build();
app.MapGet("/health",()=>Results.Json(new{status="ready",dedicated,secure=tls != null,certificateSha256=tls?.Fingerprint,processId=Environment.ProcessId,directoryPort=runtime.DirectoryPort,loginPort=runtime.LoginPort,gamePort=runtime.GamePort,saveProfile=new{profile.Id,profile.Name,directory=Path.GetFullPath(saves)},contentSelection,data=runtime.Router.Status(),bots=runtime.Router.Bots.All().Count}));
if (dedicated) DedicatedAdmin.Map(app,runtime,storageRoot,root,args.Contains("--supervised"));
else DebugApi.Map(app,runtime);
await app.RunAsync();
} catch(Exception error) { Bnsm.Server.ServerDiagnostics.Error("Host startup/runtime failure: "+error);throw; }
