# MS2133 AutoCrop Studio

MS2133 采集卡的 Windows 工具，支持实时预览、画面裁剪、固件备份和刷写。

**[下载 Windows 版（已内置固件）](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/releases/latest/download/MS2133-AutoCrop-Studio.exe)**

适用于 Windows 10 / 11 64 位。下载后直接打开 EXE，无需安装或另找固件。

## 怎么刷固件

1. **备份**　接好采集卡，停止采集。打开「固件管理」，确认选对设备，点击「双读备份」并保存原文件。
2. **生成**　点击「生成固件」，保留「内置固件」，选择模式，点击「生成并检查」。这一步不会写入设备。
3. **写入**　确认固件与板卡兼容后，点击「写入设备」。写入期间请勿拔线或断电。

## 选哪个模式？

- **普通模式**适合日常采集，保留原有分辨率和视频格式。
- **电竞模式**截取画面中心的正方形区域。USB 3.0 下可选 640、512、416、320、256 像素五种边长，目标 240 fps。

只想看画面，打开「实时预览」即可，无需刷机。

![设备总览](docs/screenshots/01-dashboard.png)

[详细说明与源码构建](docs/guide.md) · [版本下载](https://github.com/AriseFX/MS2133-AutoCrop-Studio-OSS/releases) · [源码许可](LICENSE)
