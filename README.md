# ImageConverter · 图片格式转换工具

Windows JPEG/PNG/BMP/SVG/EPS 图片互转，优先保留像素和矢量内容。

**作者：Ningwei (@JuneoXIE) 与 OpenAI Codex 协作开发。** 用户提出需求和测试反馈，OpenAI Codex 协助设计、实现、排错与打包。本仓库由 [@JuneoXIE](https://github.com/JuneoXIE) 维护，不是 OpenAI 官方产品。

## 下载与运行

**[下载当前 Windows 版本](https://github.com/JuneoXIE/ImageConverter/releases/latest)** · Windows 10/11 x64，需系统 .NET Framework 4.8。

1. 下载完整 ZIP，保留所有配套引擎文件。
2. 运行 `ImageConverter.exe`，选择图片及目标格式。
3. JPEG 质量或矢量转位图 DPI 可调；结果另存原目录，不覆盖原件。

## 功能与范围

- JPEG、PNG、BMP、SVG、EPS 单图互转。
- PNG 优先保留像素和透明度；位图转 SVG 是内嵌图片，不是自动矢量描摹。
- JPEG 仍有损；JPEG/BMP/EPS 透明部分合成白底。
- SVG/EPS 尽量保留路径，复杂效果可能局部栅格化；仅支持标准文本头单页 EPS。

## 从源码构建

需要 Windows .NET Framework 4.8：
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File source/build.ps1
```
输出在仓库根目录。运行需从 Release 完整 ZIP 获取 `engine`；源码仓库不提交大型引擎二进制。

## 使用说明与验证边界

20 个跨格式方向、像素/透明度/DPI/EXIF/中文路径及重名保护已有样例验证，不保证覆盖所有 SVG/EPS 特性。

详细说明见 [使用说明](docs/使用说明.txt)。这是截至 **2026-12-11** 的现有版本公开归档，本次发布未改动应用功能或重新编译 exe。

## License

原项目自编代码采用 **AGPL-3.0-or-later**，详见 [LICENSE](LICENSE)。第三方模型、引擎及运行库保留各自许可证，不能据此统一重新授权。

Ghostscript 为 AGPL；微软 VC Runtime 使用微软单独条款。Release 同时提供 Ghostscript 上游源码归档；图片转换还附主要渲染库源码。详见 `licenses/` 与第三方来源文件。

## 作者与协作

- **Ningwei / [JuneoXIE](https://github.com/JuneoXIE)**：需求、反馈、项目所有者与维护者。
- **OpenAI Codex**：协作开发助手。

欢迎通过 Issues 反馈可复现问题；请勿上传 API Key、个人文档或其他敏感信息。
