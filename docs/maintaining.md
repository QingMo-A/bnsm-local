# 维护公开源码

公开仓库和保留原版文件的开发仓库使用独立 Git 历史。日常开发可编辑 `overlay/` 的自有模块，或先在私有开发工作区验证，再将审阅后的改动同步回来。需要重新导出时，在新的公开候选目录中运行 `python tools/export_overlay.py --private-repository <本地开发仓库>`。已有覆盖目录不会被覆盖。

客户端补丁保存输入与输出的 SHA-256，以及插入内容。旧文件只从本机基底读取。更新补丁时复核改动来源，尤其是带原版引用的 Unity 资源。原版或基于原版加工的模型、皮肤、字体、音频、表数据和程序集继续放在本地。

提交前先检查 `git status --short`，再运行 `python tools/check_public.py` 和 `git diff --cached --check`。用一次干净克隆和自备基底验证 `hydrate` 与 `build-server`。正式客户端的发布包、安全签名、用户存档和原版资源都留在本机。

原版资源处理的三个步骤可单独运行。更换 APK、热更新资源或 AssetRipper 版本容易改变导出的 GUID 和反编译文本。要支持新的本地基底，先对照补丁输入校验，再单独验证 Unity 场景引用及启动。保存兼容版本记录和修复步骤即可。

## 当前验证范围

- 已验证原版 APK 解包和启动图标的校验，另用现有 Windows Mono 版验证了解包和 ILSpy 反编译。
- 已用 AssetRipper 2.0.0 将 APK 内容和本地可读的程序集导出为 Unity 工程，核对了原版主场景文件。
- 客户端补丁逐文件从 v28 输入重建并校验。另用干净克隆导入现有开发基底，通过了 .NET 服务端核心和 Windows Unity 客户端编译。
- APK 或 Windows 发行包提取结果到当前可玩版之间，仍需要兼容开发基底和本地派生资源。


## 最近同步的游戏源码

更新覆盖阵营对决、探索与天梯、门派奖励、好友体力、一统天下阵亡状态、活动礼包和兑换、装备图鉴及物品出处。通用数据模组接口同时用于客户端和共用服务端核心。可选模组清单及打包工具在 `feature/mod-tools`。

客户端补丁优先接受 v28 源码，也接受上一版公开覆盖层或文件哈希匹配的本地开发源码。先执行 `hydrate` 再构建。客户端编译需准备 `patches/client.json` 中的 `localGenerated` 输入。需要额外补齐素材时，按相对路径将文件放入自备的 `--local-extras` 目录。


## 部署和平台工具

Ubuntu 独立服脚本位于 `overlay/ServerBuildSource/WindowsHost/Ubuntu`。Windows 独立服脚本在同级 `Dedicated` 目录。iOS 助手和 Xcode 构建脚本位于 `overlay/IosSaveManager` 和 `overlay/Tools/iOS`。

运行 Windows 预览启动脚本前，需自备游戏和本地服务端安装。可选启动画面使用同目录的 `StartupSplash.png`。Rust 启动器源码在独立的 `feature/rust-launcher` 分支。
