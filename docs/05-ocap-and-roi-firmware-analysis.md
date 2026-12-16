# 05. 样本固件与配套桌面工具静态对比笔记

本节记录前期调研过程中对多份参考样本的静态结构分析，用于明确“公版微调”、“纯 HID Recovery 引导”、“开源 ROI 固件”和“商业 V3 定制固件”四种路线的差异。

> 所有结论均基于本地静态分析（PE 头/导入表/只读段/8051 机器码/USB 描述符解析），未执行任何目标程序，仓库内不包含任何原始二进制文件。

---

## 1. 四类固件/工具架构对比

| 样本类别 | 架构特征 | 体积 / 结构 | 是否含 UVC 采集 | 是否含硬件裁剪 |
| :--- | :--- | :--- | :--- | :--- |
| **原厂公版整片备份（`factory.bin`）** | 宏晶微 MS2133 标准 Keil C51 3-Bank + Image 2 + 尾区 | 512 KiB（前 `0x18034` 为 Image 1，后接 `3C C3 4F 4F` Image 2） | 是 | 否 |
| **公版改名/微调版（`OCapIII_20261125Fix.bin`）** | 基于公版 MS2133 架构修改，保留 `MACROSILICON` / `20210623` / `HJW` EDID，仅等长替换设备名为 `OCap3Video` / `OCap3Audio`（10 字符） | 119,037 B（`0x18034` Image 1 + `0x5095` Image 2） | 是（USB3 MJPEG 4K60/2K144/1080p240，UAC 仍为 48kHz/16-bit 立体声） | **否**（仅有 21 条公版 HID 指令，无 `0x55` 裁剪命令，无 UVC XU） |
| **开源/社区 ROI 固件（`ROI_V0.10_1029.bin`）** | 单 `0x18034` 启动容器，内置 6 档正方形 240fps ROI 模式（192/256/320/416/512/640）、265 B Report ID 1、`0x52/0x53` 维护/控制命令、低延迟帧存配置及 `0xFC8E` 去锐化 | 98,356 B（`0x18034`） | 是 | **是**（但内部写死了 `5E 60 12` / `5E 60 13` Flash 白名单） |
| **桌面工具内嵌 Recovery Loader（`BFC9000.exe` `.rdata` 提取观察）** | 3 份 Keil C51 从零编写的纯 HID 极简 8051 小程序（MS2131S `bcdDevice=0x3101`、MS2133 `bcdDevice=0x3301`、MS2133 `V3-SETUP1` 含 AES S-Box） | `5,940 B` (`0x1734`) × 2<br>`11,572 B` (`0x2D34`) × 1 | **否**（仅 1 个 HID 接口，无 UVC/UAC） | **否**（仅用于恢复模式读 Flash UID、安全刷写与展开安装） |

---

## 2. 关键技术启示（可直接借鉴到本项目）

1. **为什么纯 HID Recovery Loader 可以完全脱离官方 SDK 从零写？**
   * 从内嵌的 `OCAPRAM-LOADER1`（5.8 KiB）可以看到，它只碰了约 20 个 XDATA 寄存器（`0xD140`–`0xD156`、`0xF00B`–`0xF73C`），完全不涉及 HDMI RX/TX、Scaler、MJPEG 编码或 UVC 协议栈。
   * 如果未来我们希望为 `MS2133-AutoCrop-Studio` 提供更可靠的 RAM 临时引导刷机模式（避免边跑视频边擦写 Flash），完全可以参考这一架构，只实现“USB HID + SPI Flash 读写”。

2. **音频“高清化”实测教训：一定要核对 UAC 描述符与 RAM 拷贝逻辑**
   * 在 `OCapIII_20261125Fix.bin` 中，尽管文件名标注了“音频高清化”，但静态解码 USB 2.0（`0x02414`）与 USB 3.0（`0x0280C`）配置描述符，其 UAC 1.0 均写死为 `48 kHz / 16-bit / 2ch`（`EP 0x82 maxPkt=192 B`），且启动拷贝代码（`0x1AB0`–`0x1AF2`）未做运行时改写。
   * 这说明文件名上的“音频优化”发生在 HDMI 输入 EDID（开放 24-bit/192 kHz LPCM 声明）或芯片内部音频接收/混音寄存器层，而非 USB UAC 输出层。在我们的管理套件里，应该**直接读取并真实展示当前设备的实际 UAC / UVC 描述符**，避免黑盒误解。

3. **桌面工具与浏览器 WebHID 的工程取舍**
   * `BFC9000.exe` 采用 **Rust + egui/eframe + Windows Media Foundation + `hidapi`**，桌面单文件体验好，支持本地预览和复杂流程；
   * `ms2133-webhid-flasher` 采用 **TypeScript + React + WebHID + WebRTC UVC**，在 Chrome/Edge 下天然跨平台（Windows / macOS），零安装即可完成 HID 探测、EDID/Flash 读写和端到端延迟测试。
   * 我们的 `MS2133-AutoCrop-Studio` 可以把核心协议层（HID 命令、容器校验、Patcher 引擎）抽象成独立模块，优先支持 Python CLI（方便寄存器逆向与 Patcher 迭代）+ WebHID / 桌面 UI。
