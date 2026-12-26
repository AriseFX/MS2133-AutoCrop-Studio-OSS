# 07. OCap 固件 `ROI_V0.10` 深度 8051 反汇编：MS2133 硬件 ROI 裁剪与 240fps DMA 完整管线

本文分析了 OCap 固件 `ROI_V0.10_1029.bin` 的 8051 机器码，**彻底修正了早期仅凭静态扫描对 `0xF610`–`0xF616` 的猜测**，完整还原了 MS2133 硅片级 **1:1 硬件 ROI 裁剪、亚像素微调、Scaler 旁路、去锐化、双通道帧存 DMA 与影子寄存器提交触发** 的精确伪代码。

---

## 1. 最核心的纠正与突破

> [!IMPORTANT]
> **MS2133 真正的 `(X, Y)` 硬件裁剪不在 `0xF610`–`0xF616`，而在帧存双通道 DMA 引擎 `0xF597`–`0xF59F`（Luma / Ch0）与 `0xFE97`–`0xFE9F`（Chroma / Ch1）中！**
>
> * `0xF59C` / `0xF59E` 与 `0xFE9C` / `0xFE9E` 控制 4 像素粗粒度裁剪起点 `(X_start >> 2, Y_start)`；
> * `0xF648` / `0xF64A` 负责把 `X_start % 4` 的亚四像素余数在输出时序阶段精确裁齐；
> * `0xF610`–`0xF616` 实际表示视频输入/输出有效宽高（而非坐标起止）；
> * 所有 16 位视频寄存器均为 **小端序（Little-Endian：`[addr]=lo`, `[addr+1]=hi`）**，由 `B0:6991` 实证。

---

## 2. 16 位寄存器写入辅助函数（`B0:6991`）与字节序实证

Keil C51 在 8051 内部使用大端序存放 16 位变量（`R4=hi, R5=lo`），但 `B0:6991`（由 `B0:68E2` / `B2:C3D8` 跳入）写入外设 XDATA 寄存器时明确按**小端序**落盘：

```c
// B0:6991: write_u16_le(uint16_t reg /* R6:R7 */, uint16_t val /* R4:R5 */)
void write_u16_le(uint16_t reg, uint16_t val) {
    XDATA[reg]     = (uint8_t)(val & 0xFF);        // 低字节先写
    XDATA[reg + 1] = (uint8_t)((val >> 8) & 0xFF); // 高字节后写
}
```

---

## 3. 硬件 ROI 裁剪主函数完整还原（`B2:D8E7`–`B2:DDDE`）

### 3.1 入口判定与中心坐标计算（`B2:D907`–`B2:D9E5`）

`ROI_V0.10` 首先检查目标输出分辨率是否属于支持的方形 ROI 档位（`0x0280=640`、`0x0140=320`、`0x0100=256`、`0x01A0=416` 等），且当前 HDMI 输入宽高均大于等于目标裁剪宽高，然后调用 `B2:F4D4` 计算居中裁剪坐标：

```c
// B2:F4D4: center_offset(in_dim, out_dim) = ((in_dim - out_dim) >> 1) & ~1
uint16_t x_start = ((in_w - out_w) >> 1) & 0xFFFE;   // 存入 XDATA 0x39D4..0x39D5（偶像素对齐）
uint16_t y_start = ((in_h - out_h) >> 1) & 0xFFFE;   // 存入 XDATA 0x39D6..0x39D7（偶行对齐）

// 因为 DMA 水平读取按 4 像素（64-bit）突发对齐，实际抓取宽度须向 4 像素向上取整
uint16_t x_rem        = x_start & 0x0003;            // 亚四像素水平余数 (0 或 2)
uint16_t crop_w_align = (out_w + x_rem + 3) & 0xFFFC;// 存入 XDATA 0x39D8..0x39D9
uint16_t crop_h       = out_h;                       // 存入 XDATA 0x39DA..0x39DB

uint16_t v_total      = out_h + 0x002D;              // OutH + 45，存入 0x39DC..0x39DD
uint16_t v_de_end     = out_h + 0x001B;              // OutH + 27，存入 0x39DE..0x39DF
```

### 3.2 去锐化与前端控制（`B2:DAB5`–`B2:DB36`）

在重写 DMA 和时序前，固件先关闭后处理强锐化并把输入/输出有效尺寸写入 `0xF610`–`0xF616`：

```c
XDATA[0xF04C] &= 0xF9;
XDATA[0xFC80] |= 0x01;
XDATA[0xFC85] &= 0xFD;
XDATA[0xFC84]  = 0x40;               // 另有初始化路径 B2:A5F4 写 0x7A
XDATA[0xFC8E] &= 0xEE;               // 关键！清 bit 0 & bit 4：彻底关闭锐化白边
// B2:A605 亦清 XDATA[0xFC8F] &= 0xFE

XDATA[0xF618]  = (XDATA[0xF618] & 0xF8) | 0x03;
XDATA[0xF636]  = (XDATA[0xF636] & 0x83) | 0x42;
XDATA[0xF604]  = (XDATA[0xF604] & 0xC3) | 0x04;
XDATA[0xF605]  = (XDATA[0xF605] & 0x0F) | 0x30;
XDATA[0xF606] &= 0x03;

// 视频输入/输出有效尺寸（注意：不是 X/Y 坐标！）
write_u16_le(0xF610, crop_w_align);  // Input Active Width
write_u16_le(0xF612, crop_h);        // Input Active Height
write_u16_le(0xF614, crop_w_align);  // Post-Input Active Width
write_u16_le(0xF616, crop_h);        // Post-Input Active Height
```

### 3.3 双通道帧存 DMA 硬件裁剪引擎（`B2:DB38`–`B2:DD04`）

这是 **MS2133 实现 1:1 硬件 ROI 裁剪与 240fps 极低延迟的核心**。固件循环两次（`ch = 0` 基址 `0xF500` 对应 Luma / Path 0；`ch = 1` 基址 `0xFE00` 对应 Chroma / Path 1）：

```c
for (uint8_t ch = 0; ch < 2; ch++) {
    uint16_t base = (ch == 0) ? 0xF500 : 0xFE00;

    // 1) DMA 模式与突发参数
    XDATA[base + 0x81]  = (mode == 2) ? 0x22 : 0x2A;
    XDATA[base + 0x8B]  = (mode == 2) ? 0x00 : 0x20;
    XDATA[base + 0x83]  = 0x0A;
    XDATA[base + 0x8C]  = 0x2A;
    XDATA[base + 0x82] &= 0x3F;
    XDATA[base + 0x8E] &= 0xDD;

    // 2) 真正的硬件 ROI 裁切窗口寄存器！（小端 16 位）
    write_u16_le(base + 0x97, crop_w_align >> 2);              // 抓取宽度（4 像素突发单位）
    write_u16_le(base + 0x99, crop_w_align >> 2);              // 行步幅 Stride（4 像素突发单位）
    write_u16_le(base + 0x9C, (ch == 0) ? y_start              // Y 起点（Luma 原始行号）
                                        : (y_start >> 1));     // Y 起点（Chroma YUV420 半高行号，B0:7005）
    write_u16_le(base + 0x9E, x_start >> 2);                   // X 起点（4 像素突发偏移）

    // 3) 片内 SDRAM 双缓冲 Ping-Pong 读写基址（24 位）
    XDATA[base + 0xA4] = (mode == 2 || ch == 1) ? 0x01 : 0x00;
    write_u24(base + 0x91, rd_buf0);               // Read Buffer 0
    write_u24(base + 0x94, rd_buf0 + frame_bytes); // Read Buffer 1
    write_u24(base + 0x84, wr_buf0);               // Write Buffer 0
    write_u24(base + 0x87, wr_buf0 + frame_bytes); // Write Buffer 1
}

// 4) 开启帧存通道
XDATA[0xF5BF] = (mode == 2) ? 0x00 : 0x07;
```

> [!TIP]
> **动态平移 `(X, Y)` 裁剪框的重大启示**：
> 当采集流已运行在某个裁切输出尺寸下时，**只需要通过 `0xB6`（或自定义 HID 命令）同步更新这 6 个 16 位寄存器 + 1 个触发位**，即可在不断流的前提下动态移动硬件 ROI 视口：
> 1. `0xF59C` = `Y`、`0xFE9C` = `Y >> 1`
> 2. `0xF59E` = `X >> 2`、`0xFE9E` = `X >> 2`
> 3. `0xF648` = `0x60 + (X & 3)`、`0xF64A` = `OutW + 0x60 + (X & 3)`
> 4. `0xF65E = 0x00; 0xF600 |= 0x01;`（影子提交）
>
> *(注：若 `X` 始终保持 **4 像素对齐**，则 `X & 3 == 0`，连 `crop_w_align` 与 `0xF648`/`0xF64A` 都不需要变！)*

### 3.4 Scaler 1:1 旁路、输出时序微调与影子提交（`B2:DD05`–`B2:DDD4`）

```c
// 1) Scaler 输入/输出尺寸全部设为 OutW x OutH（1:1 零缩放）
write_u16_le(0xF622, out_w);
write_u16_le(0xF624, out_h);
write_u16_le(0xF626, out_w);
write_u16_le(0xF628, out_h);

// 2) 强制开启水平 & 垂直 Scaler 旁路（B2:C663..C6B2 实证 bit 1 = Bypass，bit 7 = Master）
XDATA[0xF632] |= 0x82;               // H-Scaler Bypass
XDATA[0xF633] |= 0x82;               // V-Scaler Bypass

// 3) 输出时序发生器 + 亚四像素水平精裁
write_u16_le(0xF638, out_w + 0x0118);          // HTotal = OutW + 280
write_u16_le(0xF63A, v_total);                 // VTotal = OutH + 45
write_u16_le(0xF63C, 0x002C);                  // HSync  = 44
write_u16_le(0xF63E, 0x0005);                  // VSync  = 5
write_u16_le(0xF640, 0x0060);                  // HDE Start = 96
write_u16_le(0xF642, out_w + 0x0060);          // HDE End   = OutW + 96
write_u16_le(0xF644, 0x0014);                  // VDE Start = 20
write_u16_le(0xF646, v_de_end);                // VDE End   = OutH + 27
write_u16_le(0xF648, 0x0060 + (x_start & 3));  // 精裁 H-Start（扣掉 X%4 多抓的像素）
write_u16_le(0xF64A, out_w + 0x0060 + (x_start & 3)); // 精裁 H-End
write_u16_le(0xF64C, 0x0014);                  // 精裁 V-Start
write_u16_le(0xF64E, v_de_end);                // 精裁 V-End

// 4) 影子寄存器提交生效（B2:F09A 实证！）
XDATA[0xF65E]  = 0x00;
XDATA[0xF600] |= 0x01;
```

---

## 4. `ROI_V0.10` 的动态 UVC 描述符构建机制（`B1:E2A0`–`B1:E377`）

在静态分析 `ROI_V0.10_1029.bin` 的 Flash 代码区时，会发现其静态 USB 3.0 UVC 描述符（`0x00E95`）仍写着公版分辨率（`1920×1080`、`1280×720`、`720×576`、`720×480`、`640×480`）。它之所以在主机端枚举出 `640×640` / `416×416` / `320×320` / `256×256` @ **240fps**，是因为固件启动拷贝描述符到 XDATA（`0x1356+`）后，在 **`B1:E2A0`–`B1:E377`** 动态重写了每个 `VS_FRAME` 的：

* `+0x05..+0x08`：`wWidth` / `wHeight`（来自查表 `0x02069` / `0x020DD`）
* `+0x0D..+0x14`：`dwMinBitRate` / `dwMaxBitRate`（240fps 时乘 `0xF0=240`，60fps 时乘 `0x3C=60`）
* `+0x15..+0x18`：`dwMaxVideoFrameBufferSize`
* `+0x19`：`bFrameIntervalType`
* `+0x1A..+0x25`：`dwFrameInterval[0..2]`（如 `0x0000A2C2` = `41666 × 100ns` ≈ `240.00 fps`）

对于我们的 **二进制 Patcher** 而言，有两种等价路径：
* **最简路径（方案 A）**：直接静态改写 Flash 中 USB 3.0 描述符（`0x0280C` 附近）和内部大端分辨率 LUT，零额外动态拼装代码；
* **进阶路径**：在初始化拷贝到 XDATA `0x1356` 后动态补丁描述符，可从 SPI Flash 尾区读取用户自定义 ROI 列表。

---

## 5. 关键寄存器速查表（实卡 `0xB5`/`0xB6` 核对清单）

| 地址 | 位宽/字节序 | 通道/模块 | 精确含义（静态反汇编实证） |
| :--- | :--- | :--- | :--- |
| `0xF58A` / `0xFE8A` | u8 | DMA 状态 | bit 2 (`0x04`) = 视频端点正在采集（Flash 刷写前必须为 0） |
| `0xF597` / `0xFE97` | u16 LE | DMA 裁切 | 水平抓取宽 `CropW_align >> 2`（4 像素单位） |
| `0xF599` / `0xFE99` | u16 LE | DMA 裁切 | 行步幅 Stride `CropW_align >> 2` |
| `0xF59C` / `0xFE9C` | u16 LE | **DMA Y 起点** | `0xF59C = Y_start`（Luma），`0xFE9C = Y_start >> 1`（Chroma） |
| `0xF59E` / `0xFE9E` | u16 LE | **DMA X 起点** | `X_start >> 2`（4 像素对齐起点） |
| `0xF5BF` | u8 | DMA 使能 | `0x07` = 启用帧存裁切通道，`0x00` = 关闭 |
| `0xF600` / `0xF65E` | u8 | **影子提交** | `0xF65E = 0x00; 0xF600 |= 0x01` 提交新参数生效 |
| `0xF610`–`0xF616` | 4×u16 LE | 输入尺寸 | `InW, InH, ActiveW, ActiveH`（并非 X/Y 起点） |
| `0xF622`–`0xF628` | 4×u16 LE | Scaler 尺寸 | `SrcW, SrcH, DstW, DstH`（1:1 裁切时全相等） |
| `0xF632` / `0xF633` | u8 | **Scaler 旁路** | bit 1 (`0x02`) = H/V Scaler Bypass；bit 7 (`0x80`) = Master |
| `0xF638`–`0xF646` | 8×u16 LE | 输出时序 | HTotal / VTotal / HSync / VSync / HDE / VDE |
| `0xF648`–`0xF64E` | 4×u16 LE | **亚像素精裁** | `H_Start = 0x60 + (X & 3)`，`H_End = OutW + 0x60 + (X & 3)` |
| `0xFC8E` / `0xFC8F` | u8 | **锐化开关** | `0xFC8E &= 0xEE`、`0xFC8F &= 0xFE` 关闭锐化白边 |
| `0xFE00`–`0xFE27` | u8/u16 | MJPEG/UVC 输出 | 编码与 USB 输出宽高及启动位 `0xFE20` bit 0 |
