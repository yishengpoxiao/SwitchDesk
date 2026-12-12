<div align="center">
  <h1>SwitchDesk · 破晓</h1>
  <p>游戏、存档与文件管理工具</p>
  <p><a href="https://github.com/yishengpoxiao/SwitchDesk/releases">下载安装包</a> · <a href="docs/BUILD.md">构建与使用</a> · <a href="docs/STATUS.md">验证与限制</a> · <a href="README.en.md">English</a></p>
</div>

由 **一生破晓**（[yishengpoxiao](https://github.com/yishengpoxiao)）基于 [Humboldt-Zh/SwitchDesk](https://github.com/Humboldt-Zh/SwitchDesk) 改进，采用 [GPL-3.0](LICENSE)，保留原项目及[第三方署名](THIRD-PARTY-NOTICES.md)。

Windows 游戏库可在封面和列表之间切换。主机页集中显示存储空间和系统信息，设置页按用途分组。

[金手指查找与导入](docs/BUILD.md#金手指查找与导入)支持本地文件和社区库。打开 **游戏详情 → 金手指**，按游戏与已安装版本查找社区文件，或拖入本地文件和多游戏合集。预览目标目录、勾选小节，确认后写入并复读校验。已有构建会保留，社区查找和资源下载页导入的文件默认停用。请核对实际 Build ID 后再启用。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/library-dark.png">
  <img src="docs/images/library-light.png" alt="SwitchDesk 破晓界面，使用合成展示数据">
</picture>

支持游戏库整理、存档备份、SD／FTP 文件管理、资源下载，以及 DBI 和 SysDVR 入口。Windows 提供桌面端，macOS 提供命令行端。

**0.3.0-dev.6 为开发预览。** 下载后核对 `SHA256SUMS.txt`，Windows 解压运行 `SwitchDesk.exe`。Switch 配套需要 Atmosphère。跨平台存档迁移尚未开放，原生 HOME 隐藏关闭。本轮未做真机验收，具体范围见[状态说明](docs/STATUS.md)。发布包附匹配源码与校验摘要。
