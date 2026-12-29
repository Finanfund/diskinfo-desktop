# DISK info

Windows 上的本地硬盘监控面板。看见硬盘变热时，不必在三个窗口间来回切换：把鼠标停在温度曲线上，旁边的读取、写入曲线会同时显示那个时刻的数据。需要看清细节，点曲线标题放大；再点一次或按 Esc 回到三图。

[观看 24 秒演示](docs/media/diskinfo-demo.mp4) · [下载 Windows 便携版](https://github.com/Finanfund/diskinfo-desktop/releases/latest)

https://github.com/user-attachments/assets/90a5b1d9-c9d9-4208-b6fb-53df511ea16d


![程序内采集的监控界面：温度、读写曲线和 SMART 属性表；图中两块硬盘均为虚构设备。](https://raw.githubusercontent.com/Finanfund/diskinfo-desktop/main/docs/media/overview.png)

这是独立的 WPF 桌面应用，不是 CrystalDiskInfo 的官方发行版。

## 快速上手

1. 下载 `DiskInfo-1.1.0-windows-x64.zip`，完整解压。在 Windows 11 x64、.NET Framework 4.8 环境下双击 **DiskInfo.exe**。请保留 `tools` 子目录；不需要安装额外服务。
2. 默认以普通权限启动。在部分 USB 转接盒或 NVMe 设备上，获取完整 SMART 数据可能需要管理员权限。缺少属性时显示横线，不把缺测当成零。
3. 在顶栏切换硬盘，按 **F5** 立即刷新，按 **F6** 重新检测热插拔的设备。齿轮菜单可以切换主题、修改采集间隔和托盘行为；默认关闭窗口会缩到系统托盘。

| 视图 | 可查看的内容 |
| --- | --- |
| 概览 | 支持时显示健康度、温度、通电时长和累计读写。SSD 的寿命百分比是厂商估计，并非剩余天数。 |
| 历史 | 看最近 1 小时至 1 年的温度与区间平均读写速率。无数据的时段不补点。 |
| 设备详情 | 型号、接口、固件与转速集中显示。序列号默认仅显示末四位。 |
| SMART | 查看可获取的 ATA 或 NVMe 属性，切换原始值进制。健康状态不能替代备份。 |

## 兼容范围与数据

支持 Windows 11 x64，读取依赖 Windows 存储接口和 smartmontools 7.5。所能读取的项目取决于设备固件、SATA/USB 桥、驱动和权限。未验证所有 NVMe、SATA 或 USB 设备；不承诺 RAID、虚拟盘或其他系统可用。读写曲线来自 Windows 物理磁盘计数，并非由本程序对磁盘执行基准测试。

默认每 10 分钟查询 SMART，约每分钟读取一次 Windows I/O 计数。后台已有磁盘访问，或者 USB 桥本身有休眠策略时，实际转动状态可能不同。设置和历史保存在 `%LOCALAPPDATA%\DiskInfoDesktop`；普通运行无需联网。设备详情、数据库和复制出的诊断信息可能包含硬件标识，请勿直接公开。

**手动停转不是安全弹出。** 仅在核实为非系统 ATA 机械盘、身份一致、未检测到活动且用户确认时才请求待机；请求之前先结束写入。「已暂停」表示程序停止对该盘轮询，不能证明盘片已经停转。桥接芯片可能忽略命令，其他程序也可能再次唤醒硬盘。

## 源码构建与验证

使用 Windows 11 x64、.NET Framework 4.8、Visual Studio Build Tools 的 Roslyn/MSBuild 及 Windows 自带的 winsqlite3.dll：

```powershell
.\Build.ps1 -Test
```

输出 `build\DiskInfo.exe`。默认测试只跑合成 SMART 样本、磁盘身份和待机保护、临时 SQLite 历史、WPF 窗口及隐私设置，不查询或控制实际设备。但直接启动正式程序会开始枚举并采集本机硬盘。

要生成自带 SMART 依赖的便携包，还需要 Python 3 和 7-Zip。下面的脚本从上游下载并核验固定版本，只提取列明的文件，不执行安装器：

```powershell
.\packaging\Prepare-Tools.ps1
python .\packaging\make_portable.py --vendor .\build\vendor --out .\dist\DiskInfo-1.1.0-windows-x64.zip
```

[第三方组件及许可](third-party/NOTICE.md) · [演示的录制方式](demo/README.md)
