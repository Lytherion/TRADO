# TRADO 2.0

TRADO 是一款 Windows 本地任务提醒工具，支持按 A 股交易日安排提醒。把阅读、浇花、还书等日常计划放进时间流，到点后选择完成或延后。

**[下载 Windows x64 版](https://github.com/Lytherion/TRADO/releases/latest)** · [版本记录](https://github.com/Lytherion/TRADO/releases)

![日常计划、阅读提醒与出游备忘](docs/images/daily-plans.png)

## 快速开始

1. 下载发布页中的 `TRADO-2.0.1-win-x64.zip`，解压到常用目录，双击 `Trado.exe`。无需安装 Python 或 .NET。
2. 点击「新建任务」，或在其他应用中按 `Ctrl + Alt + 1`。提醒时间默认是一小时后。
3. 在「循环规则」里设置定期提醒，例如每季度备份一次家庭相册。点击左侧「常驻备忘」旁的 `+`，记下购物清单或出游用品。
4. 单击圆圈完成或恢复任务，双击条目编辑，右键可编辑或删除。

从 1.x 升级前，请先退出旧版。首次启动时，如果发现旧版数据库，选择「备份并导入」。新版先备份旧库，再复制到独立的数据库。**两版后续修改互不同步**，请避免同时运行。

## 常驻与提醒

点击主窗口的 **×** 会收至系统托盘，并显示置顶悬浮胶囊。拖动可改变位置，单击胶囊或双击托盘图标可恢复主窗口。当天任务全部完成后，主窗口和胶囊显示「✓ 今日任务已全部完成」。若还有逾期任务，优先显示逾期任务。

![阅读倒计时](docs/images/reading.png)

右键托盘图标可新建任务、显示或隐藏胶囊。隐藏胶囊后仍会提醒；选择「退出程序」后停止提醒。

![图书馆还书提醒](docs/images/library.png)

- 提醒在屏幕右下角置顶显示，不抢输入焦点。点击提醒后可操作。
- 到点提醒需要选择「完成」或「延后」。默认延后 9 分钟，可选快捷时长，也可以输入分钟数或小时数。
- 快捷选项只修改选择，点击「延后」或按回车确认。选择「下个交易日」会安排到下一个 A 股交易日的 **09:00**。
- 循环任务生成新实例时会清理该规则未完成的旧实例，包括普通延后。明确选择「下个交易日」时，本次任务会独立保留，不影响下一次例行任务。删除规则会保留已生成的任务。

## 交易日循环

![定期备份家庭相册](docs/images/photo-backup.png)

| 周期 | 可选规则 |
| --- | --- |
| 每交易日 | 每个交易日执行 |
| 每周 | 指定星期，或本周第 N 个、倒数第 N 个交易日 |
| 每月 | 指定日期，或本月第 N 个、倒数第 N 个交易日 |
| 每季度 | 指定季度内第几个月及日期，或本季度第 N 个、倒数第 N 个交易日 |

指定星期或日期可多选，遇休市可跳过、提前至上一交易日或顺延至下一交易日。多次安排落到同一天时，同一规则只生成一项任务。

TRADO 按月向深交所查询交易日历并在本地缓存。缺少有效缓存且请求失败时会提示并重试，不会将查询失败当成休市。请确保电脑时间正确、程序保持运行。

## 本地数据

任务、规则和备忘保存在本机 SQLite 数据库中。交易日历请求按月份查询，不发送任务内容。本文截图均来自模拟数据。

| 用途 | 位置 |
| --- | --- |
| 正式数据及导入备份 | `%APPDATA%\Trado2\` |
| 旧版数据 | `%APPDATA%\TaskManager\` |
| 试用数据 | `%APPDATA%\Trado2Preview\` |

备份前请从系统托盘退出程序，再复制整个正式数据目录。想先体验，可在解压目录运行 `Trado.exe --preview`，试用版与正式版不能同时运行。

## 从源码构建

需要 Windows x64 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10)。在仓库根目录执行：

```powershell
dotnet test Trado.sln -c Release
dotnet publish Trado/Trado.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o release
.\release\Trado.exe --preview
```

桌面测试会打开模拟窗口，请在交互式 Windows 桌面运行。`TRADO_TEST_COPY` 可指定旧库备份路径以验证迁移，测试仅修改临时副本。

界面使用 WPF，内嵌 Inter 字体，许可见 [Inter 字体许可](Trado/Assets/LICENSE.txt)。
