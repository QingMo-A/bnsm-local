#!/usr/bin/env python3
"""Ubuntu launcher and loopback-only administrator client for the shared host."""
import argparse
import fcntl
import ipaddress
import json
import os
from pathlib import Path
import shlex
import signal
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parent
HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))
HELP = """players [关键词]                     查玩家和UID
player <UID或完整账号>               查等级、经验和余额
items <中文名或物品ID>               查物品
give <UID或完整账号> <物品ID> <数量> 发放物品
level <UID或完整账号> <目标等级>     提升等级
currency <UID或完整账号> gold|cash <增减量>
audit <UID或完整账号>                查管理员修改记录
invite [UID或完整账号]               签发TLS连接凭据
revoke <UID或完整账号>               撤销凭据和会话
status / save / stop / restart       状态、存档、停服、重启
help / exit                         帮助、退出管理控制台"""


def load_config():
    config_path = Path(os.environ.get("BNSM_SERVER_CONFIG", ROOT / "server.json")).resolve()
    config = json.loads(config_path.read_text(encoding="utf-8-sig"))
    if not isinstance(config, dict):
        raise ValueError("server.json 必须是JSON对象。")
    ports = [config.get(key) for key in ("directoryPort", "loginPort", "gamePort", "adminPort")]
    if any(type(port) is not int or not 1 <= port <= 65535 for port in ports) or len(set(ports)) != 4:
        raise ValueError("四个端口必须是互不相同的1至65535整数。")
    public_ports = [config["directoryPort"], config.get("advertisedLoginPort", config["loginPort"]),
                    config.get("advertisedGamePort", config["gamePort"])]
    if any(type(port) is not int or not 1 <= port <= 65535 for port in public_ports) or len(set(public_ports)) != 3:
        raise ValueError("目录、登录和游戏的对外端口必须是互不相同的1至65535整数。")
    if type(config.get("allowLegacyLan", False)) is not bool:
        raise ValueError("allowLegacyLan 必须为true或false。")
    return config


def storage():
    return Path(os.environ.get("BNSM_SAVE_ROOT", ROOT / "ServerData")).resolve()


def host_binary():
    binary = ROOT / "Server/Bnsm.LocalServer"
    if not binary.is_file():
        raise ValueError("找不到Server/Bnsm.LocalServer，请完整解压Ubuntu服务端包。")
    return str(binary)


def relative_file(value):
    if not isinstance(value, str):
        raise ValueError("证书及密码文件路径必须是字符串。")
    path = Path(value)
    path = path if path.is_absolute() else ROOT / path
    if not path.is_file():
        raise ValueError("文件不存在：" + str(path))
    return str(path.resolve())


def network(config):
    address = config.get("address") or ""
    if not isinstance(address, str):
        raise ValueError("address 必须为IPv4地址字符串。")
    if not address:
        address = "127.0.0.1"
        if config.get("tlsCertificate") or config.get("allowLegacyLan"):
            try:
                with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as route:
                    route.connect(("192.0.2.1", 9))  # Select a route without sending a datagram.
                    address = route.getsockname()[0]
            except OSError:
                pass
    advertised = ipaddress.IPv4Address(address)
    listen = ipaddress.IPv4Address(config.get("listenAddress") or address)
    if advertised.is_unspecified or advertised.is_multicast or listen.is_multicast:
        raise ValueError("address 必须是玩家可连接的IPv4地址，不能是0.0.0.0或组播地址。")
    if not listen.is_loopback and advertised.is_loopback:
        raise ValueError("对外监听时，address 不能填写回环地址。")
    return str(listen), str(advertised)


def run_server():
    config = load_config()
    listen, address = network(config)
    saves = storage()
    saves.mkdir(parents=True, exist_ok=True)
    lock = (saves / ".supervisor.lock").open("a+b")
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        lock.close()
        raise ValueError("该ServerData已有启动器运行，请用server-console.sh管理现有服务端。")
    arguments = [host_binary(), "--dedicated", "--supervised", "--external", "--content-root", str(ROOT),
                 "--save-root", str(saves), "--listen-address", listen, "--advertised-address", address]
    for field, option in (("directoryPort", "--directory-port"), ("loginPort", "--login-port"),
                          ("gamePort", "--game-port"), ("adminPort", "--debug-port")):
        arguments.extend([option, str(config[field])])
    for field, option in (("advertisedLoginPort", "--advertised-login-port"),
                          ("advertisedGamePort", "--advertised-game-port")):
        if field in config:
            arguments.extend([option, str(config[field])])
    if config.get("tlsCertificate"):
        arguments.extend(["--tls-certificate", relative_file(config["tlsCertificate"])])
        if config.get("tlsPasswordFile"):
            arguments.extend(["--tls-password-file", relative_file(config["tlsPasswordFile"])])
    elif config.get("allowLegacyLan"):
        arguments.append("--allow-legacy-lan")
    elif not ipaddress.IPv4Address(listen).is_loopback:
        raise ValueError("外部连接请配置TLS证书；仅可信局域网兼容时可显式开启allowLegacyLan。")
    print("游戏连接地址 {}，目录端口 {}；登录/战斗端口 {}/{}".format(
        address, config["directoryPort"], config.get("advertisedLoginPort", config["loginPort"]),
        config.get("advertisedGamePort", config["gamePort"])), flush=True)
    print("管理员接口仅监听127.0.0.1:{}，另开终端执行 ./server-console.sh".format(config["adminPort"]), flush=True)
    child = None
    stopping = False

    def stop(signum, _frame):
        nonlocal stopping
        stopping = True
        if child is not None and child.poll() is None:
            try:
                os.killpg(child.pid, signum)
            except ProcessLookupError:
                pass

    previous = {sig: signal.signal(sig, stop) for sig in (signal.SIGINT, signal.SIGTERM)}
    try:
        while not stopping:
            child = subprocess.Popen(arguments, cwd=ROOT, start_new_session=True)
            # A stop can arrive while Popen is returning, before child is assigned.
            if stopping and child.poll() is None:
                os.killpg(child.pid, signal.SIGTERM)
            code = child.wait()
            if stopping:
                return 0
            if code != 75:
                return code if code >= 0 else 128 - code
            print("存档已保存，正在启动新进程。", flush=True)
        return 0
    finally:
        for sig, handler in previous.items():
            signal.signal(sig, handler)
        lock.close()


def endpoint():
    return "http://127.0.0.1:{}".format(load_config()["adminPort"])


def request(path, data=None, authenticated=True):
    headers = {}
    if authenticated:
        key = storage() / "admin-key.txt"
        if not key.is_file():
            raise ValueError("请先运行 ./start-server.sh 开服。")
        headers["X-Bnsm-Admin"] = key.read_text(encoding="utf-8-sig").strip()
    body = None if data is None else json.dumps(data, ensure_ascii=False).encode("utf-8")
    if body is not None:
        headers["Content-Type"] = "application/json; charset=utf-8"
    req = urllib.request.Request(endpoint() + path, data=body, headers=headers)
    for attempt in range(2):
        try:
            with HTTP.open(req, timeout=25) as response:
                result = json.load(response)
            if result.get("ok") is False:
                raise ValueError(result.get("message") or result.get("error") or "操作失败。")
            return result
        except urllib.error.HTTPError as error:
            if error.code == 401:
                raise ValueError("管理员认证失败，请检查ServerData及当前运行的服务端。") from None
            raise ValueError("服务端返回HTTP {}。".format(error.code)) from None
        except (urllib.error.URLError, TimeoutError):
            if attempt:
                raise ValueError("无法连接本机管理接口，请检查服务端是否运行及adminPort。") from None
            # Reuse the same request UUID/body when an acknowledgement is lost.
            time.sleep(.25)


def command(words):
    if not words or words[0] == "help":
        print(HELP)
        return None
    old = 0
    if words[0] in ("stop", "restart"):
        old = request("/health", authenticated=False)["processId"]
    result = request("/admin/command", {"id": str(uuid.uuid4()), "arguments": words, "expectedProcess": old})
    if words[0] in ("stop", "restart"):
        deadline = time.monotonic() + 60
        while time.monotonic() < deadline:
            try:
                with HTTP.open(endpoint() + "/health", timeout=2) as response:
                    health = json.load(response)
            except (urllib.error.URLError, TimeoutError):
                health = None
            if words[0] == "stop" and (health is None or health.get("processId") != old):
                break
            if words[0] == "restart" and health and health.get("status") == "ready" and health.get("processId") != old:
                result["newProcessId"] = health["processId"]
                break
            time.sleep(.3)
        else:
            raise ValueError("等待停服/重启超时，请查看服务端日志。")
    if words[0] == "invite":
        result["certificateSha256"] = request("/health", authenticated=False).get("certificateSha256")
    return result


def display(result):
    if result is not None:
        print(json.dumps(result, ensure_ascii=False, indent=2))


def console(words):
    if words:
        display(command(words))
        return 0
    print(HELP)
    while True:
        try:
            line = input("server> ")
        except (EOFError, KeyboardInterrupt):
            print()
            return 0
        try:
            words = shlex.split(line)
            if not words:
                continue
            if words[0] == "exit":
                return 0
            display(command(words))
        except (ValueError, OSError) as error:
            print(str(error), file=sys.stderr)


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="mode", required=True)
    sub.add_parser("run")
    sub.add_parser("check")
    terminal = sub.add_parser("console")
    terminal.add_argument("words", nargs=argparse.REMAINDER)
    bots = sub.add_parser("bots")
    bots.add_argument("action", choices=("list", "add", "configure"), nargs="?", default="list")
    bots.add_argument("--count", type=int, default=1)
    bots.add_argument("--uid", type=int)
    bots.add_argument("--strength", choices=("mixed", "casual", "regular", "expert", "legend"))
    bots.add_argument("--style", choices=("balanced", "burst", "control", "sustain", "counter"), default="balanced")
    mods = sub.add_parser("mods")
    mods.add_argument("action", choices=("list", "import", "enable", "disable", "remove"))
    mods.add_argument("target", nargs="?")
    args = parser.parse_args()
    try:
        if args.mode == "run":
            return run_server()
        if args.mode == "check":
            config = load_config()
            listen, address = network(config)
            display(dict(ok=True, binary=host_binary(), listen=listen, address=address, saveRoot=str(storage()), ports=[config[k] for k in ("directoryPort", "loginPort", "gamePort", "adminPort")]))
        elif args.mode == "console":
            return console(args.words)
        elif args.mode == "bots":
            if args.action == "list":
                display(request("/admin/bots"))
            elif args.action == "add":
                if args.count < 1:
                    raise ValueError("添加数量必须大于0。")
                display(request("/admin/bots/generate", {"count": args.count, "strength": args.strength or "mixed"}))
            else:
                if args.uid is None or args.uid <= 0:
                    raise ValueError("configure需要--uid。")
                display(request("/admin/bots/configure", {"botUid": args.uid, "strength": args.strength or "regular", "style": args.style}))
        elif args.mode == "mods":
            argv = [host_binary(), "--content-root", str(ROOT), "--save-root", str(storage()), "--mod-command", args.action]
            if args.action != "list":
                if not args.target:
                    raise ValueError("请指定模组ZIP或模组ID。")
                argv += ["--mod-file", str(Path(args.target).resolve())] if args.action == "import" else ["--mod-id", args.target]
            return subprocess.run(argv, cwd=ROOT).returncode
        return 0
    except (ValueError, OSError) as error:
        print(str(error), file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
