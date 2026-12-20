<img src="docs/icon.png" width="72" height="72" alt="CClear 泡泡图标">

# CClear

Windows 11 x64 的 C 盘空间分析和缓存清理工具。打开后自动扫描，先查看文件用途和占用，再决定清理哪些项目。

[下载 v0.2.0](https://github.com/venico/CClear/releases/tag/v0.2.0) · [版本说明](docs/v0.2.0.md) · [32 秒演示视频](https://github.com/venico/CClear/releases/download/v0.2.0/CClear-v0.2.0.mp4)

## 安装与运行

| 文件 | 用途 |
| --- | --- |
| [CClear-v0.2.0-x64.msi](https://github.com/venico/CClear/releases/download/v0.2.0/CClear-v0.2.0-x64.msi) | 安装到 Program Files，添加开始菜单入口。在系统的「已安装的应用」中卸载。 |
| [CClear-v0.2.0-x64.exe](https://github.com/venico/CClear/releases/download/v0.2.0/CClear-v0.2.0-x64.exe) | 免安装版，单文件直接运行。 |
| [SHA256SUMS.txt](https://github.com/venico/CClear/releases/download/v0.2.0/SHA256SUMS.txt) | 两个程序包的 SHA-256 校验值。 |

程序启动时请求管理员权限以扫描受保护的目录。此版本未进行代码签名，Windows 可能提示发布者未知。

## 如何清理

1. 在「空间占用」逐层查看大目录，或在「大文件」查找至少 100 MB 的文件。这两个页面只能查看。
2. 回到「清理建议」。用右侧箭头展开项目，核对路径、文件数量和影响。推荐项会自动勾选，需确认项留给你选择。检测到相关程序正在运行时，请退出后重新扫描。
3. 在「NVIDIA」分类中核对版本。安装缓存按下载版本列出，请保留准备安装的版本。显卡驱动仓库只供查看。
4. 在「已选」中检查全部项目。筛选和搜索不会取消其他勾选，清理按整项执行。点击「一键清理」并核对确认清单。

**确认后文件会永久删除，不经过回收站。** 停止清理不会恢复已经删除的文件。清理只处理扫描时列出的候选文件，并重新核验路径、身份、时间和大小。程序不强制关闭其他应用。

三个页面的路径右侧都有文件夹图标。点击目录旁的图标可在资源管理器中打开该目录，点击文件旁的图标会在所在目录中选中文件，不会运行文件。清理建议按每页 6 条列出候选文件，搜索和翻页不改变整项清理范围。仅查看项目列出目录，不生成清理清单。

目录占用按文件长度估算，共享文件可能重复计算。扫描跳过目录链接、离线文件和无法访问的位置。空间占用每层显示最大的 150 项，大文件最多显示 300 个。清理完成后会报告成功、跳过和磁盘空间变化，随后重新扫描。导出 CSV 会包含本地路径，请妥善保管。

## 从源码构建

使用 Windows 11 x64、Windows PowerShell 5.1 和系统自带的 .NET Framework 4.x。请在本地 NTFS 目录执行。

```powershell
.\build.ps1 -Test
.\package.ps1
```

- `build.ps1 -Test` 编译到 `build`，清理行为只使用隔离测试样本。测试还会校验硬链接和目录联接保护。
- `build.ps1 -Publish` 通过测试后将 CClear.exe 和 clean.ico 复制到项目目录。
- `package.ps1` 执行构建和测试，然后通过 Windows Installer 和 MakeCab 创建安装包、免安装文件和校验清单，输出到 `dist/v0.2.0`。
- [泡泡头像](src/BubbleIcon.png) 在构建时生成 16 至 256 像素的多尺寸 ICO。[QingIcon](https://qingicon.com/) 功能图标以矢量路径嵌入，见[版权和许可](docs/QingIcon.txt)。
- 清理规则见 `src/Rules.cs`，扫描与逐文件核验分别见 `src/Scan.cs` 和 `src/Files.cs`。
