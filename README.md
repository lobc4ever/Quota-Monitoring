# 桌面脉搏 · Quota Monitoring

桌面脉搏是 Windows 托盘工具。它可以在桌面悬浮窗显示 CPU、GPU、内存、磁盘和网络状态，并按需显示 Codex 剩余额度、Antigravity 模型组额度和 DeepSeek 平台余额。

## 下载与启动

1. 在 [GitHub Releases](https://github.com/lobc4ever/Quota-Monitoring/releases/latest) 下载 `DesktopPulse-*-Windows.zip`，解压到常用目录。
2. 在 Windows 10 或 11 上双击 `桌面脉搏.exe`。默认在主屏右上角显示精简悬浮窗，时钟旁会出现绿色脉搏图标。托盘图标也可能收在 `^` 菜单里。
3. 右键托盘图标，选择 **账户详情与设置…**。在 **桌面显示** 中可以选择指标、开启完整面板、设置字体和排版，或启用 **开机自启**。

按住悬浮窗可拖动。托盘菜单可锁定位置（锁定后可点击窗口下方的内容）、隐藏面板、移回主屏、立即刷新账户或退出。双击托盘图标可切换面板显示。

## 接入额度和余额

| 服务 | 设置方法 |
| --- | --- |
| ChatGPT / Codex | 安装能在终端运行的 Codex CLI，用 ChatGPT 账号登录。桌面脉搏调用本机的 `codex.exe`，通过 App Server 读取套餐和 Codex 剩余额度。 |
| Google Antigravity | 安装 Antigravity CLI，用自己的账号登录。可在终端运行 `agy -p /usage --output-format json` 检查是否返回模型组额度。如需同步套餐名称，在 **连接与订阅** 点击 **从 Antigravity CLI 同步套餐…**。 |
| DeepSeek | 在 **连接与订阅** 点击 **打开 DeepSeek 用量页**，在官方网页里登录。桌面脉搏读取充值余额和赠送余额。网页打不开时，请确认已安装 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)。 |

接入后，在 **桌面显示 → 用量与任务** 勾选要显示的服务。账户指标默认隐藏，额度重置倒计时默认开启。**连接与订阅** 可调整刷新频率并手动填写续费日期。查不到额度时，可在 **账户详情** 查看最近查询状态，并确认相应 CLI 可运行、已登录。安装 CLI 后如有修改 `PATH`，请完全退出并重启桌面脉搏。

服务文档可查阅 [Codex App Server](https://developers.openai.com/codex/app-server)、[Antigravity CLI 用量](https://antigravity.google/docs/cli/commands/usage/) 和 [DeepSeek 用量页](https://platform.deepseek.com/usage)。

## 显示与硬件

- **桌面显示** 可设置字体、颜色、描边、指标名称与行距。**文字模板** 可调整额度显示格式、整窗排版和文字替换。
- **温度** 页会显示传感器来源。CPU 温度依赖本机安装的 MSI Afterburner，GPU 温度也可由 Windows 显卡驱动提供。需要时可在该页手动连接温度源或关闭自动连接。
- 全屏 FPS 依赖 RivaTuner Statistics Server（RTSS）。在兼容的独占全屏游戏中，开启 RTSS 的 **Show On-Screen Display** 和桌面脉搏的 **悬浮窗始终置顶** 可启用游戏内显示。
- **工作中的 Harness** 默认关闭。开启后，程序在本机根据进程和会话记录判断支持的工具是否正在执行任务。

## 本地数据与重置

桌面脉搏将设置、可选的套餐报告和 DeepSeek 网页会话保存到 `%LOCALAPPDATA%\DeskPulseMonitor`。Codex 和 Antigravity 使用当前 Windows 用户已经登录的 CLI 会话。同一 Windows 用户升级时会沿用原有本地设置。

若要从默认设置重新开始，先从托盘退出，再将 `DeskPulseMonitor` 文件夹更名为备份，然后重新启动。下次接入 DeepSeek 时需要重新登录。若要停用开机自启，可在重置前取消 **桌面显示 → 开机自启**。

## 从源码构建

在 64 位 Windows 上打开 Windows PowerShell，进入项目根目录后运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本使用系统自带的 .NET Framework C# 编译器，首次构建从 NuGet 下载并校验 Microsoft WebView2 SDK。成功后生成 `桌面脉搏.exe`。随二进制分发的 SDK 许可见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
