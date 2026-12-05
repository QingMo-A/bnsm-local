# iOS 内置服体验工程

这是 Unity 6000.3.27f1 导出的 **iPhone / iPad 真机 Xcode 工程**。它包含游戏资源、IL2CPP 代码、同进程服务端和 iOS 文件/控制台接口。

**交付状态以 `delivery.json` 为准。Xcode 工程 ZIP 不是可安装 IPA。** 没有 macOS/Xcode 时无法完成原生编译；本次没有 iPhone，不声称经过真机验证。

## 在 Mac 上生成 IPA

解压到本地目录，安装完整 Xcode 并在 Xcode Settings 中选好 Command Line Tools，然后执行：

```sh
python3 build_ipa.py
```

脚本先编译真机 ARM64 应用，再生成 `Output/BnsmLocal-iOS-unsigned.ipa`。这个 IPA **必须签名后才能安装**；脚本不会把未编译的 Xcode 源码伪装成 IPA。

如果 Mac 的 Xcode 已配置开发者账号，可指定你自己的 Team ID：

```sh
python3 build_ipa.py --team YOUR_TEAM_ID --method debugging --output Output-Signed
```

需要为已登记设备导出 Ad Hoc 测试包时，可以使用 `--method release-testing`，前提是账号拥有对应证书、描述文件和设备资格。脚本不会自动上传 App Store、注册设备或保存账号密码。`package-report.json` 记录最终包的哈希及编译/签名状态。

## 首次使用

- 新建独立进度，或从“文件”选择原版导出的 `.bnsm-save.zip`。
- “存档＋日志”总包先解压，再导入里面的 `save.bnsm-save.zip`。
- 已有进度启动时自动打开；旧版本应用与原存档不被读取或覆盖。
- 猫图标打开保存、调试和导出；图标支持拖动、贴边及安全区约束。
- 分享面板可保存到“文件”，或交给已安装且支持 ZIP 分享的应用。

服务端在游戏进程内运行。切到后台时通过系统允许的短暂执行时间写入已提交进度；iOS 可以随后暂停或结束整个应用。不能保证强制结束、断电时收到最后一次回调。导出包含已提交的进度，不是战斗中途的可恢复快照。

## 必须进行的后续验证

本次的桌面核心测试和工程检查不能替代以下真机步骤：首次启动与导入、Live2D/Metal 渲染、中文输入、至少一场真实战斗及结算、后台/前台恢复、重启读档、文件分享、刘海和 iPad 布局。也尚未经过 App Store 审核。
