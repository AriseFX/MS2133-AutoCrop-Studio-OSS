# 06. MS2133-AutoCrop-Studio 系统架构与开发路线图

本项目定位于 **MS2133 采集卡一体化管理套件 + 硬件裁剪（AutoCrop / ROI）控制平台**，与 `GC573-AutoCrop-Studio` 形成互补（GC573 走 PCIe 全屏高带宽 + 软件裁切；MS2133 走便携 USB 3.0 + 硬件级 ROI 裁切与 240fps 低延迟采集）。

---

## 1. 目标功能模块

```text
MS2133-AutoCrop-Studio
├── 1. 设备管理与诊断（Device Manager）
│   ├── 枚举 VID 0x345F / PID 0x2133 & 0x0001（支持多卡）
│   ├── 实时显示 USB 2.0 / 3.0 链路速度、UVC/UAC 实际能力、Flash JEDEC ID & 容量
│   └── 支持只读 B5/C5 健康检查与一键导出诊断信息
│
├── 2. EDID 管理器（EDID Manager）
│   ├── 读取/解析/导出当前 EDID（支持 HDMI 2.0 / 600 MHz / 高刷 DTD / SAD）
│   ├── 预设高刷模板（1080p240 / 2K144 / 4K60）与自定义 .bin 写入校验
│   └── 读取本机外接显示器 EDID 克隆到采集卡
│
├── 3. 寄存器在线调试器（Register Lab - B5/B6）
│   ├── 批量 Dump 0xF5xx / 0xF6xx / 0xF8xx / 0xFCxx / 0xFExx 快照
│   ├── 跨分辨率自动 Diff（快速定位 Crop / Scaler / Stride 精确寄存器）
│   └── 在线写入 0xB6 实时预览硬件裁切与去锐化（0xFC8E）效果
│
├── 4. 固件备份、Patcher 与安全刷写（Firmware & Patcher）
│   ├── 整片 SPI Flash 双读比对备份（强制落盘确认）
│   ├── 0x18034 启动容器解析与双校验和（0x18030..0x18033）自动修复
│   ├── 模块化 8051 Patcher（改设备名、关锐化、UVC ROI 档位注入、HID 裁剪 Hook）
│   └── 仅擦写变更扇区 + 保留尾区 + 第 0 扇区最后写入 + 逐扇区回读校验
│
└── 5. 硬件裁剪控制与延迟评测（AutoCrop & Latency Bench）
    ├── 一键切换多档中心 ROI（192 / 256 / 320 / 416 / 512 / 640 @ 240fps）
    ├── 动态 (X, Y, W, H) 裁剪窗口控制（配合方案 B HID 补丁）
    └── 内置全链路端到端延迟与帧率稳定性测试（参考编码标记回环测延迟）
```

---

## 2. 分阶段路线图（Roadmap）

### Phase 0 — 研究沉淀与静态工具（当前已完成）
* [x] 完成 MS2133 vs MS2131S 芯片选型分析
* [x] 摸清 `0x18034` 容器格式、双 16 位校验和公式、Bank 0/1/2 Code Cave 与 Image 2 结构
* [x] 提取公版 UVC/UAC/EDID 描述符与全部 21 条原厂 HID 命令
* [x] 结合 `ms2133-webhid-flasher` 与 `ROI_V0.10` 明确硬件裁剪（`0xF610..0xF64E` / `0xFC8E` / `0xFE00..0xFE27`）Patcher 蓝图
* [x] 编写只读固件静态检查脚本 `tools/inspect_ms2133_bin.py`

### Phase 1 — 实卡免刷机寄存器探测（下一步优先）
* [ ] 编写 Python `hidapi` 寄存器探测工具（封装原厂 `0xB5` / `0xB6` / `0xC5` / `0xF4` 命令）
* [ ] 实卡接入 1080p / 2K / 4K HDMI 信号源，多分辨率 Dump `0xF6xx` / `0xFCxx` / `0xFExx` 并完成 Diff 确认
* [ ] 用 `0xB6` 在线验证无缩放 1:1 硬件裁切窗口与去锐化生效位，形成《实卡寄存器精确定义表》

### Phase 2 — 固件备份 + 方案 A（UVC 多档中心 ROI Patcher）
* [ ] 实现本地安全双读整片备份 + 校验工具（或复用 WebHID 协议层）
* [ ] 编写 8051 补丁汇编/C 源码（SDCC / Keil）与 Python 自动化 Patcher
* [ ] 在实卡验证 1:1 中心裁切、画质（无锐化白边）、高刷帧率及 macOS/Windows 兼容性

### Phase 3 — 管理套件 UI + 方案 B（HID 动态任意坐标硬件裁剪）
* [ ] 搭建桌面/Web 管理界面（支持实时预览、EDID 管理、裁剪框拖拽、延迟测试）
* [ ] 在固件 Bank 0 空洞挂载自定义 HID 裁剪命令（动态 `(X, Y, W, H)` + 回读校验）
* [ ] 接入自动裁剪（AutoCrop）联动能力与配置持久化
