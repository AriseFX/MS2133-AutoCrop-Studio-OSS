# MS2133 的 8051 汇编

修改固件里的指令时直接编辑这里的 `.asm` 文件。Python 每次生成固件时读取源码。Windows 版在构建时把这些文件和指令表嵌入 EXE，运行时无需安装 Python 或另外复制汇编文件。

| 文件 | 负责的功能 |
| --- | --- |
| [mjpg_clock_fix.asm](mjpg_clock_fix.asm) | MJPEG 冷启动时的时钟设置 |
| [format_remap.asm](format_remap.asm) | USB 3.0 纯裁剪模式的格式编号映射 |
| [mode_commit.asm](mode_commit.asm) | 锐化、居中裁剪、低延迟扫描与寄存器恢复 |
| [call_mjpg.asm](call_mjpg.asm)、[call_format.asm](call_format.asm)、[call_mode.asm](call_mode.asm) | 各自的调用点，长度固定为 3、8、7 字节 |
| [edid_plug.asm](edid_plug.asm)、[edid_unplug.asm](edid_unplug.asm) | 插拔环出显示器时的 EDID 保留逻辑，各占 3 字节 |

## 写法

- [8051.tbl](8051.tbl) 列出两端支持的指令和寻址方式。每行写一条指令，分号后为注释。标签单独一行，以 `:` 结尾。
- 数字支持十进制和 `0x` 十六进制。`#` 表示立即数，`$+23` 表示从当前指令的首字节向后数 23 字节。
- `IF` 和 `ENDIF` 在汇编时选择代码。三个开关分别是 `DISABLE_SHARPENING`、`NV12_ROI`、`FAST_SCANOUT`。
- 固件分析器提供原始调用地址、数据地址和装载位置。标签跳转由汇编器计算，超出地址范围或调用点大小不匹配时会停止生成。

## 验证

在仓库根目录运行 Python 测试，Windows 上再编译并运行离线检查。

```powershell
python -m unittest discover -s tests -p "test_asm8051.py" -v
.\build.ps1 -Test
```

两端共用 [输出摘要](../tests/asm8051.vectors)。如果有意更改指令，先核对受影响模式的机器码与仿真结果，再更新相应摘要。
