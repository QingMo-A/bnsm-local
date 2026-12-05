# 战灵助手 iOS

独立 SwiftUI 应用，支持 iOS 15 及以上的 iPhone 和 iPad。Bundle ID 为 `local.bnsm.iosassistant`。

- 存档页可新建、导入、重命名、切换和归档。归档可从备份恢复。导入会创建独立进度。
- 备份页可保留 ZIP、分享或导入到游戏。每次备份保留一份新文件，恢复后仍可使用原备份。
- 模组页管理声明式模组 ZIP，并可保存和加载启用配置。
- 连接页设置内置服或外部服。外部服支持目录端口、连接凭据和证书指纹。

助手可自行保留和分享文件。游戏配对后，助手在共享容器里放置单个待处理请求，配套合并端在下次冷启动、打开存档之前处理它。游戏会验证输入并更新结果，玩家回到助手即可刷新。正在游玩的进度一直存放在游戏自己的沙盒内。收到上次处理被中断的提示时，先查看最新存档列表，再决定是否重试。

## 签名配对

在同一 Apple 开发者团队中为 `local.bnsm.iosassistant` 和 `local.bnsm.iosintegrated` 注册 App ID，并将两者加入同一 App Group。默认组名为 `group.local.bnsm.shared`。如果组名需要改动，助手 Xcode 构建使用 `BNSM_APP_GROUP`，Unity 导出游戏工程时设置 `BNSM_IOS_APP_GROUP`。两个值保持一致。

打开 `BnsmAssistant.xcodeproj`，选择团队并安装到测试设备。给配套合并端使用同一组的描述文件。纯粹重签且未保留匹配的 App Group 权限时，独立备份可用，游戏联动不可用。

## macOS 构建

先将自备的 1024×1024 PNG 图标放到 `Assets.xcassets/AppIcon.appiconset/AppIcon.png`。

```sh
python3 build_ipa.py --output Output
```

结果为未签名的 ARM64 IPA。私有 GitHub Actions 使用同一脚本，并检查备份及请求队列。
