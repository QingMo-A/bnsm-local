using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class DedicatedAdmin
{
    private const int RestartExitCode = 75;
    private sealed record CommandRequest(Guid Id, string[]? Arguments, int ExpectedProcess);

    internal static void Map(WebApplication app, LocalRuntime runtime, string storageRoot, string contentRoot, bool supervised)
    {
        Directory.CreateDirectory(storageRoot);
        string path = Path.Combine(storageRoot, "admin-key.txt");
        if (!File.Exists(path))
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var writer = new StreamWriter(new FileStream(path, options));
            writer.Write(RandomNumberGenerator.GetHexString(64));
        }
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        byte[] token = Encoding.UTF8.GetBytes(File.ReadAllText(path).Trim());
        if (token.Length != 64) throw new InvalidDataException("管理员令牌文件无效。");
        bool Allowed(HttpContext request) =>
            request.Connection.RemoteIpAddress is { } address && System.Net.IPAddress.IsLoopback(address) &&
            CryptographicOperations.FixedTimeEquals(token, Encoding.UTF8.GetBytes(request.Request.Headers["X-Bnsm-Admin"].ToString()));

        var service = new LocalDebugService(runtime);
        var commands = new DedicatedPlayerCommands(runtime, contentRoot);
        bool stopping = false;
        app.MapGet("/admin/bots", (HttpContext ctx) => Allowed(ctx)
            ? Results.Json(service.Handle("GET", "/debug/bots", null, null)) : Results.Unauthorized());
        foreach (string action in new[] { "generate", "configure" })
        {
            app.MapPost("/admin/bots/" + action, async (HttpContext ctx) =>
            {
                if (!Allowed(ctx)) return Results.Unauthorized();
                if (ctx.Request.ContentLength is null or >4096) return Results.BadRequest();
                using var reader = new StreamReader(ctx.Request.Body);
                string body = await reader.ReadToEndAsync(ctx.RequestAborted);
                lock (runtime.Store.Gate)
                {
                    if (stopping) return Results.Json(DedicatedPlayerCommands.Failure("服务端正在停止。"));
                    return Results.Json(service.Handle("POST", "/debug/bots/" + action, null, body));
                }
            });
        }
        app.MapPost("/admin/command", async (HttpContext ctx) =>
        {
            if (!Allowed(ctx)) return Results.Unauthorized();
            if (ctx.Request.ContentLength is null or >4096) return Results.BadRequest();
            CommandRequest? request;
            try { request = await ctx.Request.ReadFromJsonAsync<CommandRequest>(ctx.RequestAborted); }
            catch (JsonException) { return Results.BadRequest(); }
            if (request?.Arguments is not { Length: >0 and <= 12 } args ||
                args.Any(arg => string.IsNullOrWhiteSpace(arg) || arg.Length > 128 || arg.Any(char.IsControl)))
                return Results.Json(DedicatedPlayerCommands.Failure("指令参数无效。"));

            lock (runtime.Store.Gate)
            {
                if (stopping) return Results.Json(DedicatedPlayerCommands.Failure("服务端正在停止。"));
                args[0] = args[0].ToLowerInvariant();
                if (args[0] is not ("stop" or "restart"))
                    return Results.Json(commands.Run(request.Id, args));
                if (args.Length != 1 || request.ExpectedProcess != Environment.ProcessId)
                    return Results.Json(DedicatedPlayerCommands.Failure("服务端进程已经变化，请重新执行指令。"));
                bool restart = args[0] == "restart";
                if (restart && !supervised)
                    return Results.Json(DedicatedPlayerCommands.Failure("请通过 Start-Server.cmd 或 ./start-server.sh 启动后再使用 restart。"));
                stopping = true;
                ctx.Response.OnCompleted(() =>
                {
                    if (restart) Environment.ExitCode = RestartExitCode;
                    app.Lifetime.StopApplication();
                    return Task.CompletedTask;
                });
                return Results.Json(new { ok = true, processId = Environment.ProcessId,
                    message = restart ? "正在保存并重启服务端。" : "正在保存并停止服务端。" });
            }
        });
    }
}
