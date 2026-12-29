# 这是怎样录制的

视频的上方是实际 WPF 控件的逐帧画面，而不是设计稿或界面重绘。测试程序加载与正式程序相同的 XAML、绘图库和交互处理器，只把设备和历史换成两块虚构的硬盘。按钮走原有的 Click 事件，曲线走生产图表使用的时间检查回调。窗口不显示在桌面上，不捕获屏幕或系统声音，不移动鼠标，不读取硬件或真实监控数据库。下方的章节说明在编码时加上。

在 Windows 上，先运行 `.\Build.ps1 -Demo`，再执行：

```powershell
.\build\Demo.exe .\frames
python .\demo\encode.py .\frames .\diskinfo-demo.mp4 --font "$env:WINDIR\Fonts\msyh.ttc"
```

选择一个新的空帧目录；Python 端需要 PyAV（具备 H.264 编码能力）和 Pillow。采集分辨率 1184 × 800，字幕另占 64 像素，12 帧/秒，约 24 秒。原始帧和临时数据库均不随源码发布。
