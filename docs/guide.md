# MS2133 AutoCrop Studio 使用说明

[返回首页](../README.md) · [下载 Windows x64 程序](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/releases/latest/download/MS2133-AutoCrop-Studio.exe)

## 内置固件

程序已包含 AutoCap 普通版基础固件，可离线生成普通模式和电竞模式。它用于生成候选镜像，不能代替自己采集卡的整片备份。

- [基础固件文件](../firmware/MS2133-AutoCap-1A07170E.bin) 为项目原有的 AutoCap 版本 `1A07170E`，长度 98,356 字节，包含 MJPEG 高刷新率冷启动修复。
- SHA-256 为 `1f83e8b5f3b40530c3bd27a9f88f01e8340d6e0bd65140c0a641c041052895b4`。
- 编译时程序从仓库读取这份文件，运行时从 EXE 内部加载。两次都会检查 SHA-256，无需联网或另存固件到程序目录。
- 本项目的 MIT 许可证适用于工具源码和文档。随附固件是二进制镜像，未附单独的厂商许可说明。

## 怎样选择固件

1. 先确认目标设备与所选固件兼容。停止采集，在「固件管理」点击「双读备份」，保存原始备份。
2. 点击「生成固件」。默认选用「内置固件」。如果需要使用自己的兼容普通版备份，在「基础固件」选择「当前文件」或点击「选择文件」。已经打过裁剪补丁的镜像不能作为基础固件。
3. 选择模式。默认 USB 名称为 `AutoCap`，可修改成 1 到 15 个可打印 ASCII 字符。勾选「使用当前 EDID」会应用编辑页中已校验的显示参数。
4. 点击「生成并检查」。使用「查看详情」核对结果，点击「导出固件」可另存副本。需要刷写时再单独点击「写入设备」。

| 模式 | USB 3.0 输出与设置 |
| --- | --- |
| 电竞模式 | 640、512、416、320、256 五档正方形 NV12 中心裁剪，目标 240 fps。关闭锐化，启用 v6.0 低延迟扫描并锁定环出 EDID。 |
| 普通模式 | 保留标准分辨率与视频格式，包含 MJPEG 高刷新率冷启动修复。使用自定义 EDID 时锁定环出 EDID。 |

「写入设备」需要单独确认目标、固件和备份路径。程序会先双读备份整片 Flash，然后对前 `0x18034` 字节的容器做差分擦写和逐扇区回读，保留尾区，第 0 扇区最后写入。容器校验通过无法保证硬件兼容。写入中断可能导致设备无法启动，请保持供电并提前准备恢复手段。

![设备总览](screenshots/01-dashboard.png)

[实时预览](screenshots/02-preview.png) · [画面裁剪](screenshots/07-crop.png) · [寄存器](screenshots/08-registers.png) · [EDID 编辑](screenshots/09-edid.png) · [固件管理](screenshots/03-firmware.png) · [生成固件](screenshots/10-firmware-mode.png) · [固件详情](screenshots/06-firmware-modal.png) · [操作日志](screenshots/04-logs.png) · [延迟测试](screenshots/05-latency.png)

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

## 从源码构建

在 Windows 10 或 11 x64 上安装 .NET Framework 4.8。打开 PowerShell，在项目根目录运行以下命令。

```powershell
.\build.ps1 -Test
.\MS2133-AutoCrop-Studio.exe
```

## 开发与测试

- [src](../src) 包含桌面程序、HID 通信、预览、固件和 EDID 处理代码。
- [tests](../tests) 使用内置固件和内存中的合成数据，覆盖窗口交互、输入校验、两种模式生成、USB 改名、EDID 替换和原始数据保护。测试不访问硬件。
- [tools](../tools) 包含命令行工具、界面截图和提交检查脚本。执行 `git add` 后可运行 `python tools/check_public_tree.py`，检查暂存内容。只有指定路径和摘要匹配的固件可以随仓库发布。
- 需要额外测试自己的兼容普通版镜像时，可以在本地设置环境变量 `MS2133_TEST_FIRMWARE` 为文件完整路径，再运行 `.\build.ps1 -Test`。

反馈问题时，请先去除设备标识和个人路径。请勿上传设备备份、私钥、授权记录或预编译程序。

## 参考项目

* [cryomachine/ms2133-webhid-flasher](https://github.com/cryomachine/ms2133-webhid-flasher)，用于参考 MS2133 WebHID 刷写协议、Windows 报告处理、容器校验和 U3/SPI 恢复流程。
* [steve-m/ms213x_flash](https://github.com/steve-m/ms213x_flash) / [steve-m/ms2130_patcher](https://github.com/steve-m/ms2130_patcher)，宏晶微 MS213x 跨平台刷写与画质补丁先例。
