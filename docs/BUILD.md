# 构建和测试 DiskLens

只想使用请看[下载与入门](../README.md)。本页面向 Windows 开发者。

## 完整构建

建议 Windows 11 x64、PowerShell 7.2+、Git、curl、.NET 10 SDK 和 JDK 21 x64。这里用 .NET SDK 10.0.401 和 JDK 21.0.8 验证。请选择短的普通路径，避免系统目录、网络盘和云端占位文件。运行程序需要本机 C、D 两个卷。

```powershell
git clone https://github.com/hszzhua2/DiskLens.git
Set-Location DiskLens
git checkout v0.7.0
# 让 JAVA_HOME 指向 JDK 根目录，或将 -Jdk 改为实际路径。
./scripts/Build.ps1 -Jdk $env:JAVA_HOME
./out/DiskLens/app/DiskLens.exe
```

脚本不会要求管理员权限。首次构建会访问 GitHub、SourceForge 和 NuGet。它校验下载归档的 SHA-256，获取固定的 DocFetcher 提交，编译 Java 引擎和桥接程序，发布自带 .NET 的 WPF 应用，并放入示例和许可说明。可分发的应用目录为 `out/DiskLens`，更改过的 DocFetcher 源码位于 `out/DocFetcher-source`，其余为构建中间结果。请保留原有许可与源码获取方式。

为防止残留文件混入新包，脚本要求目标工作目录不存在。再次构建可指定新的 `-Work`。若访问 SourceForge 不稳定，可传入已有的上游 Git 工作树及缓存。验证 v0.7.0 发行包时使用了此方式。缓存文件仍会校验，并且 Git 必须能读取对应提交。

```powershell
./scripts/Build.ps1 -Jdk $env:JAVA_HOME -DocFetcherCache D:\src\docfetcher -Cache D:\cache\DiskLens -Work D:\build\DiskLens07
```

缓存中的归档名分别是 `WinDirStat.zip` 和 `OpenJDK21U-jre_x64_windows_hotspot_21.0.13.1_2.zip`。构建时不需要直接运行这些下载文件。

## 回归测试

请在测试账户中运行，需要 .NET 10 桌面运行时、可写的 C 和 D 两个 NTFS 卷及当前用户的凭据管理器。建议将仓库放在 C 盘普通目录。最小化或切换显示器可能干扰 UI 测试。测试使用工作目录中的合成数据，跨盘往返会在 D 盘程序数据目录中创建临时测试文件。运行中还会创建临时测试凭据，使用两个本机模拟地址检查服务商切换，完成后清理测试凭据。测试不使用真实模型账号。

```powershell
./scripts/Test.ps1
# 若验证的是解压后的发行包，可以显式指定 app 目录
./scripts/Test.ps1 -App 'D:\Apps\DiskLens\app' -TempRoot 'C:\Dev\DiskLensTests'
```

通过时会打印 `UI PASS`。保留的测试日志和截图可能带有本机路径，请勿直接提交。只有测试构建才定义 SELFTEST。日常程序中不启用该入口。

## 主要模块

| 文件 | 负责范围 |
| --- | --- |
| [Catalog.cs](../src/Catalog.cs)、[Local.cs](../src/Local.cs) | 导入扫描结果，处理 SQLite、文件路径和 Java 子进程 |
| [DeskWorker.java](../src/DeskWorker.java) | DocFetcher 文档解析、Lucene 正文索引与查询 |
| [Versions.cs](../src/Versions.cs)、[Space.cs](../src/Space.cs) | 比较版本、汇总目录占用 |
| [Organizer.cs](../src/Organizer.cs) | 移动和改名，跨盘校验及撤销 |
| [Providers.cs](../src/Providers.cs)、[AssistantService.cs](../src/AssistantService.cs) | 接口配置、凭据、请求预览和问答 |
| [MiniWindow.xaml.cs](../src/MiniWindow.xaml.cs)、[Tray.cs](../src/Tray.cs) | 悬浮窗和系统托盘 |

请阅读[第三方组件说明](../THIRD_PARTY.md)。如果仅修改图标，在 Windows PowerShell 中运行 `./src/DesignIcon.ps1` 后重新构建。
