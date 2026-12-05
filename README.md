<p align="center"><img src="WhereError.png" width="84" alt="WhereError 图标"></p>
<h1 align="center">WhereError</h1>
<p align="center">游戏闪退或电脑突然重启？查看故障发生前的硬件读数和 Windows 事件。</p>
<p align="center"><a href="https://github.com/gu-reni/WhereError/releases/download/v1.1/WhereError.exe"><strong>下载 WhereError 1.1 · Windows x64</strong></a></p>

WhereError 是一款中文 Windows 托盘工具。它在后台记录硬件读数和软件故障。游戏闪退后可以立即查看崩溃报告；整机意外重启后，可以对照最后几分钟的采样和 Windows 系统事件。你可以复制报告，把故障前后的情况发给帮你排查的人。

<p align="center"><img src="WhereError-preview.png" width="620" alt="WhereError 主窗口，显示 CPU 和 GPU 温度、传感器明细分类、搜索及本地报告入口"></p>

*截图中的读数和软件事件为演示数据。*

## v1.1 更新

- 新增持续更新的当前运行报告，以及按程序和时间保存的软件崩溃、无响应报告。
- 整机意外中断后，归档上一次运行的快照、软件事件和硬件指标。
- 传感器指标支持中文名称、硬件分类和中英文搜索。
- 支持导出报告快照及删除单份历史报告。

## 快速开始

1. 下载 **WhereError.exe** 并双击。首次启动需要一次管理员确认，以安装后台服务及所需的 PawnIO 驱动。LibreHardwareMonitor 已内置。
2. 在「传感器读数」下确认最近采样时间正在更新，然后关闭窗口去玩游戏。首次启用默认开启开机自启，关闭窗口会收进托盘。
3. 从开始菜单打开 WhereError，点击「当前运行报告」即可查看本次开机的采样时间和软件事件。也可以在「软件故障」或「整机异常中断」中选一份历史报告查看、复制。

### 查找指标

传感器列表按 CPU、显卡、内存、存储、主板与散热、网络、电池与供电等分类。可以在全部指标或某一分类内搜索中文名称、英文原名、设备型号和单位。多个关键词用空格分隔，例如「显卡 解码」。按 Esc 清空搜索。整机诊断报告中的采样明细也按相同分类汇总。

### 三种报告

| 报告 | 生成时机与内容 |
| --- | --- |
| 当前运行报告 | 开始记录即创建固定文件 `Data/当前运行报告.txt`。约每 30 秒刷新，并在同一次开机中保留按时间排列的软件崩溃及无响应事件；打开的窗口会自动刷新。 |
| 软件故障报告 | 每条 Windows Application Error 1000 或 Application Hang 1002 事件单独保存，文件名含时间、程序名和事件记录号。可查看故障模块、异常代码、故障前的采样和相关 Windows 事件。正常退出或没有相应 Windows 事件的闪退无法据此确认。文件位于 `Data/reports/软件故障`。 |
| 整机异常中断报告 | 下次启动发现非正常中断证据时，把上一轮运行快照、软件事件和整机分析保存到 `Data/reports`。文件名注明发现时间；正常关机和计划重启本身不触发归档。长按电源键和意外掉电可能留下相似的记录。 |

支持 64 位 Windows 10（1809 或更新）和 Windows 11，需要 .NET Framework 4.7.2 或更新版本。

打开报告后可点击「导出报告」或「导出当前快照」，将窗口中的内容保存为独立的 UTF-8 文本。软件故障和整机异常报告窗口还提供「删除报告」；确认文件名后永久移除该份报告，Windows 可能要求管理员确认。当前运行报告和外部导出副本仍然保留。

## 报告能告诉你什么？

| 故障线索 | 报告如何解读 |
| --- | --- |
| 显卡发生超时 | 区分已恢复的显示驱动超时和 Windows 报告的蓝屏停止码。若出现 0x116，可进一步排查显卡超时恢复失败。 |
| 温度或功耗异常 | 查看最后一次有效读数，以及 10 秒、60 秒和 5 分钟窗口的峰值。支持的显卡还会记录热限制标志。 |
| Windows 报告硬件错误 | 列出 WHEA 事件的时间、来源和记录号，可回到 Windows 事件查看器核对。 |
| 只有异常关机事件 | 报告将原因标为未定。单凭 Kernel-Power 41 无法区分停电、死机后强制重启或未能写出转储的蓝屏。 |

## 后台记录与数据保存

- **传感器覆盖**包括 CPU、显卡、内存、主板、存储、网络和电池，具体指标取决于硬件及驱动。缺少有效温度时显示「暂无读数」。
- **采样频率**通常约为 5 秒。检测到较高 CPU 或 GPU 负载后，基础采样提高到约每秒一次，扩展传感器维持约 5 秒一次。
- **断电恢复**采用独立写盘线程和逐条校验。有新数据时约每 3 秒请求刷盘，重启后可跳过损坏的日志尾部。最后有效采样与断电瞬间之间可能有缺口。
- **本地文件**位于 `%ProgramFiles%\WhereError\Data`。其中 `sessions` 保留最近三次系统启动的滚动日志，`reports` 单独保存文本报告。
- **停止与移除**可通过主窗口暂停记录、切换开机自启，或从托盘菜单移除后台服务。历史数据保留；共享的 PawnIO 驱动可在 Windows 已安装的应用中管理。

## 从源码构建

在 64 位 Windows 上克隆仓库，从仓库根目录运行 PowerShell：

```powershell
.\build.ps1
.\tests\test.ps1
```

构建脚本校验仓库中离线依赖的 SHA-256，生成单文件 `WhereError.exe`。测试覆盖日志截断恢复、会话匹配、温度缺失和显卡超时等情形。

## 第三方组件

传感器读取使用 [LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6)，底层硬件访问使用 [PawnIO 2.2.0](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0)。组件来源与许可见 [第三方说明](vendor/ThirdParty.txt)、[LibreHardwareMonitor 许可证](vendor/LibreHardwareMonitor-LICENSE.txt)及[上游声明](vendor/Upstream-notices.txt)。
