# 组件、源码及许可

[MIT](LICENSE) 适用于 DiskLens 自写的程序、构建工具和文档。上游软件和运行时保留各自的许可。此项目与各上游项目独立，软件名称仅用于说明依赖。

| 组件 | 版本与源代码 | 使用方式与许可 |
| --- | --- | --- |
| WinDirStat | [v2.9.3](https://github.com/windirstat/windirstat/releases/tag/release/v2.9.3) · [对应源代码](https://github.com/windirstat/windirstat/tree/40d77b693e1e1059aba21412268b3cbaa09cec62) | 独立进程。原版 x64 文件以便携模式运行，提供单独的 ini。通过 /SaveTo 交换结果。GPL-3.0-or-later。 |
| DocFetcher | [版本 1.1.27 对应的源码树](https://sourceforge.net/p/docfetcher/code/ci/1a22d23a029d2368c821ea39c0ddbcf44f91c202/tree/) | [EPL-1.0](https://www.eclipse.org/legal/epl-v10.html)。编译过程将两处改动应用到工作副本，具体见下文。 |
| Apache Lucene | [6.6.3](https://archive.apache.org/dist/lucene/java/6.6.3/) | Apache-2.0，采用上述 DocFetcher 版本所带的库。 |
| Java 运行时 | [Eclipse Temurin 21.0.13.1+2](https://github.com/adoptium/temurin21-binaries/releases/tag/jdk-21.0.13.1%2B2) | 原始 Windows x64 JRE，许可见 jre/legal，含 GPLv2 和 Classpath Exception 等。 |
| .NET、WPF、Microsoft.Data.Sqlite | [dotnet/runtime](https://github.com/dotnet/runtime) · [WPF](https://github.com/dotnet/wpf) · [EF Core](https://github.com/dotnet/efcore) | 此次发布使用 10.0.12，MIT，详见运行包的许可文件。 |
| SQLitePCLRaw 与 SQLite | [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) · [SQLite](https://sqlite.org/copyright.html) | SQLitePCLRaw 2.1.12，Copyright 2014-2024 SourceGear, LLC，Apache-2.0。SQLite 为公有领域。 |

## DocFetcher 改动

2026 年 12 月，hszzhua2 在 DiskLens 构建流程中调整了两个源文件，改动后的 DocFetcher 部分继续采用 EPL-1.0。

- `ParseService.java` 去掉无界面工作进程中的 SWT 弹窗，保留解析异常。
- `MSOffice2007Parser.java` 调整解压比例与条目上限。解析进程不具备安全沙箱的隔离能力。

构建步骤见 [BuildEngine.ps1](scripts/BuildEngine.ps1)。发行包中 Java 依赖来自固定的 DocFetcher 源码树，许可证、版权声明及源文件按原许可保留。UnRAR 相关代码不得用于开发与 RAR 或 WinRAR 兼容的压缩程序。程序不提供压缩包索引和压缩功能。

## 获取发行版所用源码

在[同一发行页](https://github.com/hszzhua2/DiskLens/releases/tag/v0.7.0)可下载 WinDirStat 源码、包含本项目改动的 DocFetcher 源码及其上游提供的依赖源包、Temurin 对应源码以及 DiskLens 源码。各组件可独立获取与替换，源码包和许可文本不表示各上游为本项目提供支持。

界面主题参考 [EVA UI](https://www.ff.bio/ui/evangelion)，图标与控件由本项目用 WPF 矢量绘制。仓库不包含参考照片。
