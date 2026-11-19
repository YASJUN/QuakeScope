# QuakeScope
QuakeScope 是一款面向 Windows 的东亚地震态势桌面应用。它使用
[Wolfx Open API](https://api.wolfx.jp/) 聚合中国地震台网、气象厅和四川地震预警信息，
在原生 WPF 地图中展示震中、震级、烈度、深度与发布时间。

![QuakeScope 主界面](docs/screenshot.png)

## 功能

- CENC 与 JMA 最近 50 条地震速报聚合
- JMA、CENC、四川三路 EEW WebSocket 实时监听
- EEW 与历史列表完全分离，支持多个活动事件同时更新、取消与最终报
- 严格过滤 WebSocket 心跳与无效坐标消息，避免错误自动定位
- 基于 JMA2001/JB 走时表按深度插值绘制实时 P 波、S 波传播圈
- 等比例 Web Mercator 地图，在窗口最大化或缩放时不会拉伸变形
- 按显示 DPI 缓存静态底图，预留平移边缘，拖动与松开后复用像素，减少复杂 GeoJSON 重绘
- 中国、日本、东亚和全球视图，支持滚轮缩放、拖动与震中点选
- 日本 47 都道府县边界与气象厅地震信息细分区域离线图层
- 亮色、暗色及跟随系统主题，可在设置窗口即时切换
- 自定义所在地标记、启动视图、刷新频率、波圈标签及 EEW 自动聚焦设置
- 根据所在地计算 EEW 震中距离与 S 波预计到达状态
- 历史速报按来源、最低震级与地点筛选
- 地图内独立 EEW 信息条、多个活动事件轮播/手动切换、地震详情与震级分色
- 紧凑记录栏、地图区域快捷切换与本地时钟
- 排除训练报、假定震源与不确定深度的传播估算，未知坐标不会被补成 0
- 90 秒自动刷新、手动刷新和网络失败本地缓存
- 离线内置中国标准地图、日本行政区与世界底图，不依赖地图 Key 或在线瓦片

> 本应用仅供防灾信息参考，不替代当地政府、气象或地震主管部门的正式发布。

## 运行要求

- Windows 10 或 Windows 11（x64）
- 源码运行需要 [.NET 10 SDK](https://dotnet.microsoft.com/download)
- `artifacts/publish/QuakeScope.exe` 为自包含便携版，无需预装 .NET

## 开发

```powershell
dotnet build QuakeScope.slnx
dotnet run --project src/QuakeScope/QuakeScope.csproj
```

离线回归检查（不连接实时源、不读写所在地设置）：

```powershell
dotnet run --project tests/QuakeScope.Checks -c Release
```

性能测试方法、数据及局限见 [PERF.md](PERF.md)。

发布单文件 Windows 版本：

```powershell
dotnet publish src/QuakeScope/QuakeScope.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/publish
```

## 数据与地图

- 地震与预警数据：[Wolfx Open API](https://wolfx.jp/docs/open-api)；[WebSocket 说明](https://wolfx.jp/zh/docs/websocket)
- 世界底图：[world.geo.json](https://github.com/johan/world.geo.json)，来源为 Natural Earth；中国地图叠加中国标准地图边界
- 日本地图：应用内置 47 都道府县与气象厅地震信息细分区域数据
- P/S 波传播：应用内置 JMA2001/JB 走时表，按震源深度与距离插值

API 数据的可用性与授权归各数据提供方所有。本仓库的应用代码采用 MIT License。

接口兼容依据 2026-11-19 重新核对的公开文档：优先使用 `Magnitude`，保留旧字段 `Magunitude` 的读取兼容；
按消息类型识别 EEW，忽略 `heartbeat`、`pong` 及其他数据流消息。
JMA 的训练报、假定震源、最大预测震度单独发布和未知深度，不参与 P/S 波圈或到达时间计算。
这些限制不能代替完整的官方预警判定，请以正式发布为准。

本项目由 Codex 与 GPT-5.6 Sol 协助生成。
