# MS2133 AutoCrop Studio

面向 MS2133 USB 3.0 采集卡的 Windows 桌面工具，集成视频预览、硬件裁剪、寄存器对比、EDID 编辑、固件备份与刷写、延迟测试。桌面端使用 C# 和 WinForms，命令行工具使用 Python。

[![Build](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/actions/workflows/build.yml/badge.svg)](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/actions/workflows/build.yml)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6)](build.ps1)
[![Runtime](https://img.shields.io/badge/.NET%20Framework-4.x%20(Zero%20Deps)-512BD4)](build.ps1)
[![License](https://img.shields.io/badge/License-MIT-10B981)](LICENSE)

## 快速开始

推荐 Windows 10 或 11 x64 和 .NET Framework 4.8。无需安装第三方 C# 包。可在 PowerShell 中运行以下命令，从源码构建并执行离线测试。

```powershell
git clone https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS.git
cd MS2133-AutoCrop-Studio-OSS
.\build.ps1 -Test
.\MS2133-AutoCrop-Studio.exe
```

也可以登录 GitHub，在 [Windows 构建记录](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/actions/workflows/build.yml) 中选择 `main` 分支成功的运行，下载 `MS2133-AutoCrop-Studio-win-x64`。解压后可用 `Get-FileHash .\MS2133-AutoCrop-Studio.exe` 对照包内的 `SHA256SUMS.txt`。

![设备总览](docs/screenshots/01-dashboard.png)

[实时预览](docs/screenshots/02-preview.png) · [画面裁剪](docs/screenshots/07-crop.png) · [寄存器](docs/screenshots/08-registers.png) · [EDID 编辑](docs/screenshots/09-edid.png) · [固件管理](docs/screenshots/03-firmware.png) · [生成固件](docs/screenshots/10-firmware-mode.png) · [固件详情](docs/screenshots/06-firmware-modal.png) · [操作日志](docs/screenshots/04-logs.png) · [延迟测试](docs/screenshots/05-latency.png)

## 固件模式

**开源版不附带基础固件、设备备份或可刷写的镜像。** 构建和离线测试均不需要采集卡。基础固件请使用自己设备的备份或获准使用且与设备匹配的普通版固件。

1. 选择目标 HID 设备，停止采集。在「固件管理」点击「双读备份」。两次读取一致后，程序会保存并打开备份。请另存一份原始备份。
2. 点击「生成固件」。如果已加载的镜像兼容，程序会选用它。也可用「选择文件」打开本地 `.bin` 或 `.rom`。已裁剪的镜像无法作为普通版基础固件。
3. 选择模式。默认 USB 名称为 `AutoCap`，可改成 1 到 15 个可打印 ASCII 字符。勾选「使用当前 EDID」可应用编辑页中已校验的显示参数。
4. 点击「生成并检查」，在详情中核对结果，使用「导出固件」保存副本。**生成不会写入设备。**

| 模式 | USB 3.0 输出与设置 |
| --- | --- |
| 电竞模式 | 640、512、416、320、256 五档正方形 NV12 中心裁剪，目标 240 fps。关闭锐化，启用 v6.0 低延迟扫描并锁定环出 EDID。 |
| 普通模式 | 保留标准分辨率与视频格式，包含 MJPEG 高刷新率冷启动修复。使用自定义 EDID 时锁定环出 EDID。 |

「写入设备」需要单独确认目标、固件和备份路径。程序会先双读备份整片 Flash，然后对前 `0x18034` 字节的容器做差分擦写和逐扇区回读，保留尾区，第 0 扇区最后写入。容器校验通过无法保证硬件兼容。写入中断可能导致设备无法启动，请保持供电并提前准备恢复手段。

## 桌面端操作

顶部的 HID 选择器决定检测、裁剪、备份和写入的目标。实时预览使用独立的视频源。连接多张采集卡时，请分别核对这两个选择。

| 页面 | 常用操作 |
| --- | --- |
| 设备总览 | 接入采集卡后刷新设备。关闭占用视频源的程序，再运行深度检测和双读备份。 |
| 实时预览 | 选定视频源和格式后开始采集。默认切页停止，取消勾选后可后台采集并从侧栏停止。仅压测时暂停渲染和截图。 |
| 画面裁剪 | 设置输入尺寸，选择输出预设。点击画布定位或拖动选区，聚焦画布后可用方向键微调。通过「查看写入表」核对参数。 |
| 寄存器 | 分别采集 A、B 快照并对比。可读取单个字节，写入前会显示地址和值供确认。 |
| EDID 编辑 | 使用预设或手动调整时序。可拖入 `.edid` 或 `.bin` 只读分析。支持 128、256、384、512 字节及 DP 导出文件，必要时按所选时序生成 HDMI 2.0 副本。点击「返回编辑」恢复草稿。校验通过后可导出或注入固件副本。 |
| 固件管理 | 打开或拖入 `.bin`、`.rom` 查看报告。修改 USB 名称后另存副本。备份和写入设备前请停止采集。 |
| 操作日志 | 按关键词筛选。复制和导出只包含匹配的记录，清空全部需要确认。 |
| 延迟测试 | 选择输出屏幕、视频源和格式，测量端到端延迟或运行 10 秒横线检查。也可通过 `--latency-bench` 单独启动。 |

**控件操作**　数字框可以直接输入、长按加减按钮或用上下方向键微调。下拉选项按 F4 展开，方向键移动，Enter 确认，Esc 取消。报告区支持滚轮、翻页键和文本选择。文件的打开和保存沿用 Windows 文件选择器。

**裁剪写入时机**　默认仅在点击「应用到设备」时写入。勾选「方向键实时写入设备」后，画布方向键与微调箭头会立即发送平移指令。拖动、选择预设和居中始终只更新本地选区。

**快捷键**　`Alt+1` 至 `Alt+8` 切换页面，`F5` 在实时预览和延迟测试页刷新视频源、在其他页面刷新 HID 设备，`Ctrl+F` 在日志页聚焦搜索框。

---

## 命令行工具

在仓库根目录运行。离线自检、文件分析和镜像生成都可在没有采集卡时运行。设备命令需要连接兼容采集卡。备份和生成示例使用本地文件，执行前先创建 `backups` 目录。

```bash
# 离线自检
python tools/ms2133_lab.py selftest

# 插卡后体检（先关闭 OBS/预览）
python tools/ms2133_lab.py probe --jedec

# 整片 SPI Flash 双读备份
python tools/ms2133_lab.py backup -o backups/my-ms2133-stock.bin
python tools/inspect_ms2133_bin.py backups/my-ms2133-stock.bin

# 从已校验的备份生成电竞固件并运行离线仿真
python tools/patch_ms2133_roi.py backups/my-ms2133-stock.bin ms2133-esports.bin --disable-sharpening --pure-roi --fast-scanout
```

## 开发与测试

- [src](src) 包含 WinForms 页面、自绘控件、DirectShow 预览、HID 通信、固件和 EDID 处理代码。
- [tests](tests) 使用内存中的合成数据，覆盖窗口交互、输入校验、普通模式生成和原始数据保护。合成数据不能启动设备。
- [tools](tools) 提供命令行工具、离线界面截图和提交内容检查。提交前在 `git add` 后执行 `python tools/check_public_tree.py`，检查暂存内容。
- [docs](docs) 是芯片、固件格式和协议的研究笔记，部分内容记录了早期方案。具体支持范围以当前代码和对应设备的测试为准。

如果本地有兼容的普通版固件，可在 PowerShell 中设置环境变量 `MS2133_TEST_FIRMWARE` 为其完整路径，再运行 `.\build.ps1 -Test`。这会额外检查电竞五档、USB 改名、EDID 替换和普通模式生成。测试只读取本地输入，跳过硬件访问。公共 CI 不提供该输入。

欢迎提交 Issue 和 Pull Request。请先移除日志或截图中的设备标识、本地路径等个人信息。请勿提交设备镜像、授权记录、私钥或预编译程序。

## 许可与参考

项目源代码和随附文档按 [MIT 许可证](LICENSE) 发布。用户自行提供的固件不包含在本项目的授权范围内。

* [cryomachine/ms2133-webhid-flasher](https://github.com/cryomachine/ms2133-webhid-flasher)，用于参考 MS2133 WebHID 刷写协议、Windows 报告处理、容器校验和 U3/SPI 恢复流程。
* [steve-m/ms213x_flash](https://github.com/steve-m/ms213x_flash) / [steve-m/ms2130_patcher](https://github.com/steve-m/ms2130_patcher)，宏晶微 MS213x 跨平台刷写与画质补丁先例。
