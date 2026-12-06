# S怪触发小助手（本地版）

这是面向国服卫月 API 15 的独立插件，标识为 `RankSSpawnHelperLocal`。它基于 Nuko 的 RankSSpawnHelper 修改，继承了击杀归属、触发物品规则、狩猎名称数据和熊站接口。原作采用 MIT 许可，源码和安装包均附带版权声明。[原作源码](https://github.com/Nukoooo/RankSSpawnHelper/tree/9ccbca6021dc435198aff45f9942a99f0c110523)

## 现在就在自己电脑上试用

从 GitHub 克隆源码后，先按本文末尾的构建步骤生成 DLL 和安装包。

1. 游戏内输入 `/xlsettings`，打开「实验性」里的「开发插件位置」。
2. 添加本项目 `bin\Release\RankSSpawnHelperLocal.dll` 的完整路径，保存设置。该 DLL 旁边的同名 JSON 保持在原处。
3. 输入 `/xlplugins`，在开发插件列表中启用「S怪触发小助手（本地版）」。输入 `/huntlocal` 打开窗口。

如果正在使用原版，可以先停用原版再试用。两个插件各自保存配置，共用的中文指令由先注册的插件接收。[卫月本地插件说明](https://dalamud.dev/faq/getting-started/)

## 游戏里的用法

| 页签 | 操作 |
| --- | --- |
| 本机击杀 | 本人或自己的召唤物击杀指定触发怪后，当前服务器、地图、分线的计数窗会打开。可以手动清除某一轮。发现本图 S 怪时结算该轮。默认连续 45 分钟无新击杀后清除，登出时清空本角色的记录。 |
| 触发物品 | 勾选启用，设置次数，点击「拆分并舍弃」。雷克兰德每次丢 1 个秧鸡胸脯肉，厄尔庇斯每次 5 个厄尔庇斯之鸟蛋，亚克特尔树海每次 50 个鱼粉。基拉巴尼亚湖区使用你选定的物品，按件舍弃。可以从背包右键菜单添加物品或对指定物品操作。 |
| 熊站查询 | 登录后选择 S 怪、服务器和分线，查询最早与最晚刷新时间、当前阶段和候选点位。可一次查询当前大区所有服务器。点击点位列表中的坐标会打开游戏地图。也可以启用换图查询。 |

`/获取点位` 查询当前地图和分线。`/自动拆分 2` 只拆分两次，`/自动舍弃 2` 舍弃两组已经拆好的触发物品。物品操作中可以在页签点击「停止」。

## 有域名后发布给其他人

本地试用可以先进行，选好自己的 HTTPS 网站后再做以下操作。安装与更新共用一个长期保留的清单地址。发布文件使用普通静态托管，现有网站的一个子目录即可。

1. 在网站根目录新建 `dalamud` 文件夹。假设网站是 `https://hunt.example.com`，这个文件夹的公开地址就是 `https://hunt.example.com/dalamud/`。实际操作时填写自己的域名。
2. 在电脑上双击本目录的 `Publish-Feed.cmd`，粘贴刚才的公开地址并按回车。脚本会在旁边生成 `publish` 文件夹，并显示卫月插件源的完整地址。
3. 打开宝塔的「文件」或静态托管平台的上传页面。把 `publish` 里面的版本 ZIP 先上传到网站的 `dalamud` 目录，再上传 `pluginmaster.json`。ZIP 保持压缩状态。用浏览器打开脚本显示的清单地址，应看到 JSON 数组，访问其中的 `DownloadLinkInstall` 应能下载 ZIP。
4. 在卫月设置的「实验性 → 自定义插件仓库」中添加清单地址，点击添加并保存。在插件安装器刷新列表，搜索「S怪触发小助手（本地版）」并安装。以后卫月会从这个源检查更新。

已经通过「开发插件位置」试用的电脑，改用正式插件源时先停用开发版并移除该开发路径，再从自定义源安装。使用 Nuko 原版的玩家需要首次从新源安装本地版。

## 构建和发布下一版

编辑 `RankSSpawnHelperLocal.csproj` 中的 `Version`，例如从 `1.0.0.0` 改成 `1.0.1.0`。在本目录打开 PowerShell，使用支持 .NET 10 的 SDK 和已更新的国服卫月开发库执行以下命令。

```powershell
$env:DALAMUD_HOME = Join-Path $env:APPDATA 'XIVLauncherCN\addon\Hooks\dev'
dotnet build .\RankSSpawnHelperLocal.csproj -c Release
```

安装包生成在 `bin\Release\RankSSpawnHelperLocal\latest.zip`。再次双击 `Publish-Feed.cmd`，填写上次的发布目录。先上传新版本 ZIP，再覆盖原地址的 `pluginmaster.json`。已安装本地版的玩家可以在原仓库更新。
