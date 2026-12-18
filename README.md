# SnowDrift 雪窗

[![build](https://github.com/YuHuaian011/SnowDrift/actions/workflows/build.yml/badge.svg)](https://github.com/YuHuaian011/SnowDrift/actions/workflows/build.yml)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-lightgrey)](#)

轻量、GPU 硬件加速的 Windows 10/11 原生冬日桌面降雪小软件（C# / .NET 10 + Direct3D 11 / Direct2D 1 / DirectComposition），灵感来自 Snowpane，100% 原创实现。

## 核心特性

- **GPU 硬件直出合成（不卡桌面）**：覆盖窗口使用原生 Win32 `WS_EX_NOREDIRECTIONBITMAP` + Direct2D 1 + DirectComposition（`AlphaMode.Premultiplied`），零 GPU→CPU 回读、不阻塞 DWM，独立后台渲染线程运行；窗口追踪采用自适应后台线程（桌面静止 10Hz / 拖动窗口 40Hz）。
- **三层景深物理降雪**：远景细雪、中景六角冰晶雪花与近景柔焦雪团三层自然重力飘落，每一片雪花都会真实落地并落在窗口或任务栏积雪上（不会横飞飘走或穿透满雪表面）；支持自然阵风引擎与风向风力微调。
- **可选悬挂彩灯（窗口 & 任务栏）**：沿可见窗口顶部与任务栏上沿自然垂挂柔光呼吸彩灯串（自动遵循 Z 轴遮挡裁剪，并随窗口拖动平滑跟随），支持**经典缤纷 / 暖冬星光 / 极光冰蓝** 3 种配色风格与独立开关、亮度调节。
- **真实窗口与任务栏积雪**：
  - 使用 DWM `DWMWA_EXTENDED_FRAME_BOUNDS` 精准贴合 Windows 10/11 真实窗口边缘（去除隐形阴影边距），自然收口贴合 Win11 圆角。
  - **Z 轴遮挡裁剪**：仅在窗口实际可见的顶部区域积雪，不会被后台窗口浮空穿模。
  - **物理滑落与震落**：轻拖窗口时积雪随窗移动；快速拖动、晃动、缩小或关闭窗口时，积雪会成块甩落并可二次落在下方窗口或任务栏上。
- **鼠标扫雪、气流扰动与完全点击穿透**：
  - **鼠标扫雪（可独立开关）**：划过窗口顶部或任务栏可直接扬雪扫除雪堆。
  - **鼠标气流扰动（可独立开关）**：挥动鼠标时带动空气，吹散附近飘落的雪花。
  - 覆盖窗口设置 `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，完全不影响点击、输入或 `Alt+Tab`。
- **原创互动桌面小宠物**（均可单独开关）：
  - **柴犬「团子 Mochi」**：戴红围巾的小柴犬，会在任务栏与窗口间漫步、跃起追雪花、钻雪堆抖毛、蜷缩打盹；鼠标靠近会摇尾巴互动；窗口被晃动或关闭时会撑开小红伞安全飘落。
  - **Gemini 猫娘**：粉金异色瞳、蓝紫粉渐变长发的二次元 Q 版猫娘，支持**鼠标直接拎起并拖动**到任意窗口或任务栏（且不抢焦点）；她还会挥着小雪铲撒出星光清理厚雪堆、抛星光绳攀岩或速降到不同窗口顶部作业，闲暇时堆起迷你小雪人，半空松手或窗口关闭时会撑星夜伞飘落，遇到团子还会开心贴贴打招呼。
- **多屏、全屏暂停与防截屏**：
  - 自动适配多显示器与不同 DPI 缩放（`PerMonitorV2`）。
  - 按屏幕独立检测全屏游戏 / 视频并自动暂停渲染。
  - 支持 `WDA_EXCLUDEFROMCAPTURE`，截图、录屏、会议投屏自动隐藏雪花。
  - 可选焦点窗口雪花柔和淡化、30/45/60 FPS 帧率上限与开机静默自启（`--startup`）。

## 下载与运行

从右侧 [Releases](../../releases) 页面下载对应版本（仓库内不含打包产物）：

- `SnowDrift.exe`（standalone）：完全独立单文件版（自包含 .NET 运行时，可拷到任意 Windows 10/11 x64 电脑直接双击运行）。
- `SnowDrift.exe`（lightweight）：轻量级单文件版（体积仅数百 KB，需本机已安装 .NET 10 Windows Desktop Runtime）。
- 首次直接双击运行会同时打开「设置面板」并开始下雪；点击右上角 `✕` 将隐藏到右下角系统托盘，点击托盘雪花图标可随时再次打开设置或退出。

## 源码构建与测试

环境要求：Windows 10/11 x64 + [.NET 10 SDK](https://dotnet.microsoft.com/download)。

```powershell
dotnet build SnowDrift.sln -c Release -m:1
dotnet run --project tests\SnowDrift.Tests\SnowDrift.Tests.csproj -c Release
```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源，可自由使用、修改与分发（含商业用途），请保留版权与协议声明。
