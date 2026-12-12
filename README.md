# <img src="images/icon.png" alt="" width="48" height="48"> RankSHelper

「S怪小助手」是面向国服卫月 API 15 的独立插件，标识为 `RankSHelper`。它基于 Nuko 的 RankSSpawnHelper 修改，继承了击杀归属、物品舍弃规则、狩猎名称数据和熊站接口。原作采用 MIT 许可，源码和安装包均附带版权声明。[原作源码](https://github.com/Nukoooo/RankSSpawnHelper/tree/9ccbca6021dc435198aff45f9942a99f0c110523)

## 现在就在自己电脑上试用

从 GitHub 克隆源码后，先按本文末尾的构建步骤生成 DLL 和安装包。

1. 游戏内输入 `/xlsettings`，打开「实验性」里的「开发插件位置」。
2. 添加本项目 `bin\Release\RankSHelper.dll` 的完整路径，保存设置。该 DLL 旁边的同名 JSON 保持在原处。
3. 输入 `/xlplugins`，在开发插件列表中启用「S怪小助手」。输入 `/shelper` 打开窗口。

如果正在使用原版，可以先停用原版再试用。两个插件各自保存配置。[卫月本地插件说明](https://dalamud.dev/faq/getting-started/)

## 游戏里的用法

| 页签 | 操作 |
| --- | --- |
| 计数 | 登录后自动连接。确认当前服务器、地图和分线的 S 怪已进入触发窗口期后，透明悬浮窗才会显示目标计数。括号内是本轮当前角色对该目标的贡献，重连后以服务端记录为准。顶行放置「寄了点我」和位置锁，第二行显示服务器和地图。窗口尺寸随内容自动调整，击杀或采集达标后可点「寄了点我」或输入 `/寄了`。舍弃由玩家在背包中手动完成。 |
| 当前触发周期 | 按地图和分线查看尚未成功的周期，展开可见各目标累计、已寄次数及参与者排名。报「寄了」会重新计算本轮门槛，之前的贡献继续参与本周期统计。 |
| 地图人数 | 点击「查询地图人数」或输入 `/s user`。有分线时，打开大水晶的分线选择菜单可取得各线人数及采样时间。普通玩家搜索达到 200 条时先按等级和职业拆分。同等级、同职业仍满 200 人时，再查黑涡团、双蛇党、恒辉队和未加入联军四组。所有查询按角色名和母服合并去重，仍有满组时显示「至少 N 人」。 |
| 熊站查询 | 默认进图后向熊站查询本图 S 怪，在聊天栏提示当前状态。到达最早刷新时间且记录有效时，自动弹出候选点位窗，进入强制期也会提示。可在本页关闭自动查询或弹窗。手动查询可选择 S 怪、服务器或大区，在「查询范围」里指定线号。点击候选点位的坐标会打开游戏地图。 |

`/shelper` 打开或关闭主窗口。标题栏可以最小化，点击还原按钮或输入 `/shelper` 即可恢复原尺寸。在「计数」页勾选「锁定位置」可固定悬浮窗。`/s map` 查询当前服务器、地图和分线的 S 怪候选点位，点位列表可独立滚动。

`/寄了` 与悬浮窗按钮共用门槛和 15 秒冷却。魔大陆阿济兹拉每种击杀目标各需 50 只，其余六张击杀地图各需 100 只。联网时按本服、本图、本线本轮合计判断，离线时按本机计数判断。[各地图狩猎触发条件](https://ff14.huijiwiki.com/wiki/怪物狩猎)

珂露西亚岛需要成功采集矮人棉 50 次。中拉诺西亚的 3 级拉诺西亚土壤、西拉诺西亚的拉诺西亚韭葱、西萨纳兰的铜镜、黑衣森林北部林区的审判鳐各需成功采集或钓获 1 次。翻云雾海的皇金矿或星极花任一种成功 1 次即可报告。一次采集获得多件时计 1 次。[采集触发条件](https://xn--v9x.net/hunt/sonar/) [翻云雾海](https://ffxiv.consolegameswiki.com/wiki/Gandarewa)

舍弃周期从熊站的最早可触发时间起，到本服、本图、本线首次目击 S 怪为止。每次符合下表条件的手动舍弃计 1 次。从已确认的最早可触发时间到目击时刻之间的操作进入总数和排名。概率采用结算时的熊站刷新窗口进度，从 0% 到 100%，缺少有效窗口时显示「未知」。

熊站查询失败后可立即手动重试。等待窗口的舍弃会按角色暂存，结算前取得窗口即可按原操作时间核算。如果已经目击 S 怪且熊站持续超时，较早的舍弃由计数服务暂存确认后，插件照常上报目击。服务端按结算时已确认的窗口统计，窗口仍未知时显示概率「未知」。插件每小时清理超过 7 天的本机待处理舍弃。

成功后聊天栏显示绿色消息，报「寄了」显示红色消息。事件发生时已在线并保持连接的玩家收到全服简讯，参与者另收含概率、时间、本人次数和完整排名的详情。击杀和采集的上报人也能看到详情。成功结算后该服、该图、该线的计数、舍弃明细和参与者名单随即清空。重连只同步仍在进行的周期。

| 地图 | 一次有效舍弃 |
| --- | --- |
| 雷克兰德 | 秧鸡胸脯肉至少 1 个 |
| 厄尔庇斯 | 一组至少 5 个厄尔庇斯之鸟蛋 |
| 亚克特尔树海 | 一组至少 50 个鱼粉 |
| 基拉巴尼亚湖区 | 任意普通背包物品一组 |

原生服务器信息与时间栏会在分线地图显示当前线号，进入无分线地图时自动隐藏。悬停可看最近一次打开分线菜单时的各线人数和采样时间，左键点击可打开「地图人数」页。分批搜索显示搜索期间找到的不同角色数。[游戏分线接口](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/UI/PublicInstance.cs) [玩家搜索](https://na.finalfantasyxiv.com/lodestone/playguide/db/text_command/f2d696f6845/)

## 自建联网计数服务

发布版连接 `wss://eukrasia.top/ws` 共享计数。计数服务与银山雀儿中继共用一个 Docker 服务，由维护者在独立私有仓库管理。[RankSHelperServer](https://github.com/Eukras1a/RankSHelperServer)

插件 1.2 系列使用计数协议 2。迁移部署时保留原 SQLite 数据卷，再将原 `/ws` 路径指向合并后的服务。

## 发布到卫月插件源

「S怪小助手」和「S怪小助手扩展」共用一份卫月清单。发布文件使用普通 HTTPS 静态托管。

1. 将 `RankSHelper` 和 `RankSHelperExtra` 放在同级目录，双击任一项目的 `Publish-Feed.cmd`。脚本以 Release 配置编译两个插件，统一输出到 `RankSHelper/publish/`。已有两个 ZIP 时，也可在主项目执行 `.\Publish-Feed.ps1 -PackagePath <本体ZIP> -ExtraPackagePath <扩展ZIP>`。
2. 将 `publish/RankSHelper/` 和 `publish/RankSHelperExtra/` 整目录上传到网站的 `/main/`，保留目录名和 ZIP 文件。上传完两个目录后，再将 `publish/pluginmaster.json` 上传到 `/main/pluginmaster.json`。
3. 在卫月「实验性 → 自定义插件仓库」添加 `https://eukrasia.top/main/pluginmaster.json` 并保存。刷新插件安装器即可分别安装「S怪小助手」和「S怪小助手扩展」。

已经通过「开发插件位置」试用的电脑，改用正式插件源时先停用开发版并移除该开发路径，再从自定义源安装。已安装本项目 1.0.0 版的玩家请先停用旧插件，再从同一插件源安装「S怪小助手」。卫月从 1.0.1 版开始按新标识 `RankSHelper` 识别它。

## 构建和发布下一版

发布新版本时，先递增对应插件 `.csproj` 中的 `Version`，再双击 `Publish-Feed.cmd`。编译需要支持 .NET 10 的 SDK 和国服卫月开发库。脚本使用 `DALAMUD_HOME` 指定的开发库目录，未设置时默认使用 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`。

在 Visual Studio 中打开 `RankSHelper.csproj`，选择 `Release` 和 `x64`，按 `Ctrl+Shift+B` 即可生成本地试用包 `bin\x64\Release\RankSHelper\latest.zip`。如需在 VS 里生成上传文件，可在项目目录的终端运行 `.\Publish-Feed.cmd`。

也可在本目录的 PowerShell 中单独编译本地试用包。

```powershell
$env:DALAMUD_HOME = Join-Path $env:APPDATA 'XIVLauncherCN\addon\Hooks\dev'
dotnet build .\RankSHelper.csproj -c Release
```

这条命令生成的安装包在 `bin\Release\RankSHelper\latest.zip`。
