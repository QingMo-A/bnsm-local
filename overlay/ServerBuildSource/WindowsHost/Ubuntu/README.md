# 战斗吧剑灵 Ubuntu 独立服务端

使用与 Windows 独立服相同的游戏逻辑、账号、模组校验和存档格式。自带 .NET 运行时，不必另装 .NET SDK。当前配套客户端为 1.104.0、规则版本 13 的 Windows/Android 客户端，并保持启用模组一致。本包为 Linux 服务器程序，不包含游戏客户端。

## 启动

本次提供 x64 包，对应 `uname -m` 输出 `x86_64`。在 Ubuntu 24.04 LTS 实测；依赖安装脚本同时支持 22.04 / 26.04 LTS。ARM64 机器需要另构建 `linux-arm64` 包，不能直接使用此包。解压后：

```bash
tar -xzf BnsmDedicatedServer-Ubuntu-x64.tar.gz
cd BnsmDedicatedServer-Ubuntu-x64
./install-dependencies.sh
python3 server-control.py check
./start-server.sh
```

首次开服会创建 `ServerData`，默认没有任何人机。管理员端口固定只监听本机回环地址。启动器默认同样只绑定本机；修改配置前先停服，编辑 `server.json` 后再启动才能应用。

`address` 填玩家可连接的 IPv4 地址，`listenAddress` 填本机监听地址；云服务器处于 NAT 后时可填 `listenAddress: "0.0.0.0"` 和实际公网 `address`。游戏默认使用 TCP 10101–10103，只放行这三个游戏端口，管理端口 58601 不对外开放。地址为域名时，客户端可以填域名，服务端 `address` 仍填写对应 IPv4。

公网/VPN连接按原独立服配置 `tlsCertificate`（含私钥的有效PFX证书）和可选的 `tlsPasswordFile`，相对路径从解压目录计算。开服后用 `invite` 签发玩家连接凭据，并将凭据及证书指纹私下交给玩家；客户端关闭“使用本地服务端”，按现有服务器连接设置填写地址、目录端口、TLS指纹及连接凭据。只有可信局域网兼容旧连接时才显式开启 `allowLegacyLan: true`。已经启用安全连接的存档不会因移除证书设置而自动降级。

## 管理指令

另开一个终端，在同一目录执行：

```bash
./server-console.sh
./server-console.sh players
./server-console.sh items 极魔
./server-console.sh give 1001 205081296 10
./server-console.sh level 1001 60
./server-console.sh currency 1001 gold +50000
./server-console.sh save
./server-console.sh restart
./server-console.sh stop
```

UID 或账号必须来自 `players` 列表，修改由服务端校验后保存。支持 `player`、`audit`、`invite`、`revoke`、`status`；输入 `help` 查看帮助。单条指令输出 JSON，便于运维脚本调用。HTTP 临时重试复用同一请求编号，不会重复发放或扣款。

手动添加/配置人机：

```bash
./manage-ai.sh list
./manage-ai.sh add --count 2 --strength expert
./manage-ai.sh configure --uid 1234 --strength legend --style control
```

没有自动添加人机的步骤。PvP 仍然只匹配真人；好友切磋也保留真人限制。普通剧情敌人不受影响。

停服后管理模组：

```bash
./mod-manager.sh list
./mod-manager.sh import /path/to/mod.zip
./mod-manager.sh enable qingmo.local-tools
./mod-manager.sh disable qingmo.local-tools
```

首次导入默认停用，升级包保留原启用状态。运行中不能改模组/存档。可用 `BNSM_SAVE_ROOT=/绝对路径` 选择已有工作区、`BNSM_SERVER_CONFIG=/绝对路径/server.json` 选择配置文件；管理指令须使用同样的环境变量。

## systemd 常驻运行

包内提供 `bnsm.service.example`。示例安装位置为 `/opt/bnsm`、服务用户 `bnsm`，可按自己的目录修改：

```bash
sudo useradd --system --home /opt/bnsm --shell /usr/sbin/nologin bnsm
sudo install -d -o bnsm -g bnsm -m 700 /opt/bnsm/ServerData
sudo chown -R bnsm:bnsm /opt/bnsm/ServerData
sudo cp bnsm.service.example /etc/systemd/system/bnsm.service
sudo systemctl daemon-reload
sudo systemctl enable --now bnsm
sudo journalctl -u bnsm -f
```

先将完整解压目录放到 `/opt/bnsm` 并由服务用户读取。证书/密码文件仅授予 `bnsm` 必要的读取权限。管理员执行 `sudo -u bnsm /opt/bnsm/server-console.sh status`；使用 `systemctl stop/restart bnsm` 也会先请求正常退出和保存。`restart` 指令由启动器接管退出码 75；正常 `stop` 不会被 systemd 当作故障重启。

## Windows 存档迁移与更新

在旧服务端执行 `stop` 后，完整复制其 `ServerData` 和自定义 `server.json` 到新目录；同时复制配置中引用的证书文件，并调整 Windows 绝对路径为 Linux 路径。保持工作区/账号/存档ID不变，不要从正在写入的目录只抽取 `players.json`。迁移后赋予运行用户对 `ServerData` 的所有权及读写权限。不要同时启动两份实例写同一个目录。

更新时先停服，保留 `ServerData`、自定义配置及证书，替换程序和游戏表即可。默认 UTC+8 的活动、签到和每日刷新规则不随 Ubuntu 系统时区改变。

系统库说明来自 [.NET 官方 Ubuntu 依赖文档](https://learn.microsoft.com/en-us/dotnet/core/install/linux-ubuntu-install?tabs=dotnet10)。
