<div align="center">
  <h1>SwitchDesk · Dawn</h1>
  <p>Manage your games, saves and files</p>
  <p><a href="https://github.com/yishengpoxiao/SwitchDesk/releases">Downloads</a> · <a href="docs/BUILD.md">Build &amp; setup</a> · <a href="docs/STATUS.md">Validation &amp; limits</a> · <a href="README.md">简体中文</a></p>
</div>

Maintained by **一生破晓** ([yishengpoxiao](https://github.com/yishengpoxiao)), based on [Humboldt-Zh/SwitchDesk](https://github.com/Humboldt-Zh/SwitchDesk). Licensed under [GPL-3.0](LICENSE) with original and [third-party credits](THIRD-PARTY-NOTICES.md).

The Windows library has cover and list views, with game details alongside the collection. The console page shows storage and system information. Settings are grouped by task.

Open **Game details → Cheats** to look up community files by title and installed content version or drop in local files and multi-game folders. Preview the target paths and select individual sections before writing. Existing builds are preserved. Community files and cheats imported from Downloads start disabled. Check the actual Build ID before enabling a file.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/library-dark.png">
  <img src="docs/images/library-light.png" alt="SwitchDesk Dawn interface with synthetic demo data">
</picture>

Features include game libraries, save backups, SD / FTP file management, resource downloads, and DBI / SysDVR integration. Windows has a desktop UI and macOS has a CLI. Detailed guides and the UI are in Chinese.

**0.3.0-dev.6 is a development preview.** Verify `SHA256SUMS.txt`, extract the Windows package and run `SwitchDesk.exe`. The Switch companion requires Atmosphère. Cross-platform save migration and native HOME hiding remain disabled. This edition has not undergone hardware acceptance. See [validation status](docs/STATUS.md). Releases include matching corresponding source and hashes.
