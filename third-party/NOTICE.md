# 第三方组件 / Third-party notice

DISK info starts **smartctl** as a separate process; it does not link smartmontools into the .NET assembly. The prebuilt Windows archive includes the unmodified 64-bit smartctl executable and drive database from [smartmontools 7.5](https://github.com/smartmontools/smartmontools/releases/tag/RELEASE_7_5) (r5714). Its copyright remains with the smartmontools authors and contributors.

These components are licensed under **GPL-2.0-or-later**. The portable archive ships with the original COPYING, README, manual, the complete corresponding upstream source archive `smartmontools-7.5.tar.gz` and the distributed plain-text `drivedb.h` itself. The upstream tarball includes its build and Windows packaging instructions. This dependency license applies to the smartmontools components. No separate license is granted here for the first-party application.

SHA-256 of the upstream Windows installer: `896337fcc253220614cf8cdbd5cf2321c5aa326a37a04160a672a281e6104c70`. The importer does not execute it. SHA-256 of the corresponding source archive: `690b83ca331378da9ea0d9d61008c4b22dde391387b9bbad7f29387f2595f76e`.

.NET Framework, WPF and Windows' winsqlite3 are provided by Windows and are not redistributed. Demo recording helpers use PyAV, Pillow and an installed font only at development time. No font binaries are included.
