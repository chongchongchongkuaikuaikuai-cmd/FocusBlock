# FocusBlock

极简、零后台驻留服务的 Windows 桌面硬件状态监控与番茄钟悬浮小组件（.NET Framework 4.x WPF）。

## 特性

- **进程内直读硬件传感器**：基于 `LibreHardwareMonitorLib` 与签名内核驱动 `PawnIO` 直接读取 CPU / GPU 功耗、实时频率、温度、占用率、风扇转速以及内存 / 显存占用，无需臃肿的第三方监控全家桶。
- **双折线实时图表 + 番茄钟**：悬浮卡片内集成 CPU/GPU 温度与负载双折线趋势图、内存/显存进度条及轻量番茄钟计时器。
- **Win11 桌面贴附守护**：内置 Z-order 守护机制，防止「显示桌面 (`Win+D`)」时小组件消失；支持窗口底色透明度与文字信息透明度独立调节。
- **独立安装包与卸载器**：提供一键图形化安装向导（自动部署 PawnIO 驱动、创建快捷方式与可选开机自启）及完整卸载工具。

## 下载与安装

前往 [Releases](../../releases) 下载 `FocusBlock_Setup_v1.0.exe` 运行安装即可。

## 仓库内容说明

- `installer/`：完整图形化安装器（`SetupApp.cs`）、卸载器（`UninstallApp.cs`）、图标、UAC 清单与打包脚本（`build_installer.ps1`）。
- 成品安装程序请见 [Releases](../../releases)。

## 第三方组件致谢

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)（MPL-2.0）
- [PawnIO](https://pawnio.eu/)（签名传感器驱动）

## 开源协议

本项目自研代码部分采用 MIT License。
