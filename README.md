<p align="center"><img src="WhereError.png" width="84" alt="WhereError 图标"></p>
<h1 align="center">WhereError</h1>
<p align="center">游戏突然黑屏重启？下次开机，看看故障前电脑留下了什么。</p>
<p align="center"><a href="https://github.com/gu-reni/WhereError/releases/download/v1.0/WhereError.exe"><strong>下载 WhereError 1.0 · Windows x64</strong></a></p>

WhereError 是一款中文 Windows 托盘工具。它在后台记录温度、负载和功耗等硬件指标，异常重启后将最后几分钟的采样与 Windows 系统事件放在同一份本地报告中。你可以复制报告，把故障前后的情况发给帮你排查的人。

<p align="center"><img src="WhereError-preview.png" width="620" alt="WhereError 主窗口，显示 CPU 和 GPU 温度、传感器明细及故障报告入口"></p>

## 快速开始

1. 下载 **WhereError.exe** 并双击。首次启动需要一次管理员确认，以安装后台服务及所需的 PawnIO 驱动。LibreHardwareMonitor 已内置。
2. 在「传感器读数」下确认最近采样时间正在更新，然后关闭窗口去玩游戏。首次启用默认开启开机自启，关闭窗口会收进托盘。
3. 遇到异常重启后，从开始菜单打开 WhereError，在「本地故障报告」中选择记录，点击「查看报告」。

支持 64 位 Windows 10（1809 或更新）和 Windows 11，需要 .NET Framework 4.7.2 或更新版本。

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
