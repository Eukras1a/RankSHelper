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
| 本机击杀 | 本人或自己的召唤物击杀指定怪物后，透明计数窗会显示当前地图的击杀数量。有分线时会显示线号。在有击杀触发条件的地图，可通过本页显示或隐藏计数窗，离开后自动隐藏。可在本页手动清除某一轮。发现本图 S 怪时结算该轮。默认连续 45 分钟无新击杀后清除，登出时清空本角色的记录。 |
| 物品舍弃 | 勾选「启用物品舍弃」，设置重复轮数。基拉巴尼亚湖区还需事先在本页或通过背包右键选好物品。可用 `/ss` 或「拆分并舍弃」按钮启动，在此页点击「停止」可中止操作。 |
| 熊站查询 | 默认进图后向熊站查询本图 S 怪，在聊天栏提示当前状态。到达最早刷新时间且记录有效时，自动弹出候选点位窗，进入强制期也会提示。可在本页关闭自动查询或弹窗。手动查询可选择 S 怪、服务器或大区，在「查询范围」里指定线号。点击候选点位的坐标会打开游戏地图。 |

`/shelper` 打开或关闭主窗口。`/smap` 查询当前服务器、地图和分线的 S 怪候选点位。

`/ss` 按面板设置的轮数执行，初始为 1 轮。也可以输入 `/ss 2` 临时执行两轮，支持 1 到 50 轮。插件优先舍弃符合数量的整组，大堆物品会先拆分，等背包更新后再舍弃。

| 地图 | 每轮舍弃 |
| --- | --- |
| 雷克兰德 | 秧鸡胸脯肉 1 个 |
| 厄尔庇斯 | 厄尔庇斯之鸟蛋 5 个 |
| 亚克特尔树海 | 鱼粉 50 个 |
| 基拉巴尼亚湖区 | 从预先选好的物品中逐件舍弃，数量取「湖区每轮件数」。列表为空时会提示先配置。 |

## 发布到卫月插件源

安装与更新共用一个清单地址。发布文件使用普通 HTTPS 静态托管。

1. 双击本目录的 `Publish-Feed.cmd`。脚本会先以 Release 配置编译当前源码，成功后在旁边的 `publish` 文件夹生成版本 ZIP、`icon.png` 和 `pluginmaster.json`。默认发布地址为 `https://eukrasia.top/main/`。
2. 打开宝塔的「文件」或静态托管平台的上传页面。把 `publish` 里的版本 ZIP 和 `icon.png` 先上传到网站的 `main` 目录，再上传 `pluginmaster.json`。ZIP 保持压缩状态。清单里的 `IconUrl` 指向图标，`DownloadLinkInstall` 指向安装包。
3. 在卫月设置的「实验性 → 自定义插件仓库」中添加 `https://eukrasia.top/main/pluginmaster.json` 并保存。在插件安装器刷新列表，搜索「S怪小助手」并安装。

已经通过「开发插件位置」试用的电脑，改用正式插件源时先停用开发版并移除该开发路径，再从自定义源安装。已安装本项目 1.0.0 版的玩家请先停用旧插件，再从同一插件源安装「S怪小助手」。卫月从 1.0.1 版开始按新标识 `RankSHelper` 识别它。

## 构建和发布下一版

发布新版本时，先递增 `RankSHelper.csproj` 中的 `Version`，再双击 `Publish-Feed.cmd`。编译需要支持 .NET 10 的 SDK 和国服卫月开发库。脚本使用 `DALAMUD_HOME` 指定的开发库目录，未设置时默认使用 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`。

在 Visual Studio 中打开 `RankSHelper.csproj`，选择 `Release` 和 `x64`，按 `Ctrl+Shift+B` 即可生成本地试用包 `bin\x64\Release\RankSHelper\latest.zip`。如需在 VS 里生成上传文件，可在项目目录的终端运行 `.\Publish-Feed.cmd`。

也可在本目录的 PowerShell 中单独编译本地试用包。

```powershell
$env:DALAMUD_HOME = Join-Path $env:APPDATA 'XIVLauncherCN\addon\Hooks\dev'
dotnet build .\RankSHelper.csproj -c Release
```

这条命令生成的安装包在 `bin\Release\RankSHelper\latest.zip`。
