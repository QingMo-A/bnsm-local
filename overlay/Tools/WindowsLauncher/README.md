# 战斗吧剑灵 Windows 启动器

已有 v1.106.0 游戏时，将启动器 ZIP 解压到 `Start-RecoveryGame.ps1` 所在目录。首次安装时可解压到空目录，再把 `BnsmLocal-Windows-x64.zip` 拖入启动器，游戏会安装到同目录的 `Game` 文件夹。

- 将更新 ZIP 拖到窗口，或在「程序更新」中选取文件。确认版本和读取量后点「安装所选包」。签名全量更新包可补齐缺失文件。差量补丁依赖对应的基础文件。
- 「检查更新」从配置的更新源读取清单，按实际变化的文件下载。客户端和本地服务端校验完成后一起切换。
- 「模组」可导入 ZIP、启停、移除，也可在「内容包」查看更新源提供的模组。首次导入默认关闭，升级沿用启停状态。
- 「存档与日志」可打开存档管理，或导出客户端和服务端日志。「人机配置」在本地服务端运行时可用。
- 「服务器设置」可切换本地服务端或外部服务器。保存后下次启动时生效。游戏沿用现有存档，更新源离线时可启动已安装版本。

随 ZIP 提供的 `LauncherFeed` 是针对 v1.106.0 完整包的离线增量。需要从其他版本升级或修复文件时，请配置完整更新源。`LauncherConfig.json` 中的 `feed` 支持本机目录和 HTTPS 地址。源目录需提供 `catalog.json` 及其引用的 `objects/` 文件。

## 发布

在 Windows 上使用 Rust 1.89 或更新版本构建。公开仓库的启动器源码位于 `overlay/Tools/WindowsLauncher`，进入该目录即可编译。可通过 `BNSM_LAUNCHER_ICON` 指定自备的 256×256 PNG 图标，未提供时使用系统默认图标。在 PowerShell 中将启动器的命令行输出接到管道，等待命令退出。

```powershell
cargo build --release --locked
& .\target\release\BnsmLauncher.exe keygen C:\Private\windows-feed.key | Out-Host
& .\target\release\BnsmLauncher.exe publish .\release-plan.json .\Release .\LauncherFeed C:\Private\windows-feed.key | Out-Host
& .\target\release\BnsmLauncher.exe bundle .\LauncherFeed .\BnsmLocal-Windows-FullUpdate.zip .\LauncherConfig.json | Out-Host
& .\target\release\BnsmLauncher.exe delta .\LauncherFeed .\previous-catalog.json .\BnsmLocal-Windows-Delta.zip .\LauncherConfig.json | Out-Host
```

先创建密钥所在的私有目录。保存命令输出的公钥到 `LauncherConfig.json` 的 `publicKey`。保管同一份私钥供后续发布使用。全量和差量 ZIP 均读取签名清单，生成差量时传入前一版发布清单。将 `objects/` 同步至 HTTPS 源，再替换 `catalog.json`。保留旧清单引用的对象，供下载尚未完成的客户端继续读取。若重新发布用于首次安装的完整游戏 ZIP，在新版启动器配置中的 `baseArchiveSha256` 填写经过验证的完整 ZIP 哈希。

```json
{
  "program": {
    "revision": 1,
    "title": "v1.106.0",
    "client": "UnityRebuilt/WindowsBuild-Latest",
    "server": "LocalServer/WindowsLatest"
  },
  "contents": [
    {
      "title": "冒险材料掉落 ×150",
      "file": "contents/materials.zip",
      "minimum_revision": 1
    }
  ]
}
```

路径均相对于发布命令的源目录。每次发布新程序递增 `revision`，模组版本取自 ZIP 内的 `manifest.json`。只发内容包时，可沿用当前程序描述发布合并清单，也可以用 `"program": null` 制作独立的内容源。程序差量按文件比较，压缩后的对象以 SHA-256 寻址。重试时复用已完整下载并校验的对象。
