# BilibiliLiveRecordDownLoader

[![CI](https://github.com/HMBSbige/BilibiliLiveRecordDownLoader/actions/workflows/CI.yml/badge.svg)](https://github.com/HMBSbige/BilibiliLiveRecordDownLoader/actions/workflows/CI.yml)

跨平台 B 站直播录制工具，支持 Windows、Linux 和 macOS

## 主要功能

- [x] 同时监控和录制多个直播间
- [x] 通过弹幕连接实时感知开播、下播和标题变化，并定时轮询兜底
- [x] 录制 HTTP-FLV、HLS-TS、HLS-fMP4 流，可按画质、编码和格式优先级选择
- [x] 开播提醒
- [x] 扫码登录，登录后可录制付费直播
- [x] 录制完成后自动转 MP4
- [x] fMP4 录像原地转为混合 MP4
- [x] 录制弹幕（XML），可生成 ASS 字幕，字幕里可显示 SC、上舰和礼物
- [x] 实时弹幕面板、弹幕文件查看和偏移调整，转 MP4 时可按标题变化和高能片段写入章节
- [x] 转封装、修复 FLV、剪辑片段
- [x] 托盘常驻、开机自启

## 下载

[正式版](https://github.com/HMBSbige/BilibiliLiveRecordDownLoader/releases)

[测试版](https://github.com/HMBSbige/BilibiliLiveRecordDownLoader/actions/workflows/CI.yml)

## 架构

```mermaid
flowchart TD
    Desktop["Desktop"] --> Views["Views"]

    Views --> Application["Application"]
    Views --> Infrastructure["Infrastructure"]
    Views --> ViewModels["ViewModels"]

    Application --> ApplicationContracts["Application.Contracts"]
    Application --> Domain["Domain"]
    Infrastructure --> Domain
    Infrastructure --> BilibiliLive["BilibiliLive"]
    Infrastructure --> MediaToolkit["MediaToolkit"]
    ViewModels --> ApplicationContracts

    ApplicationContracts --> DomainShared["Domain.Shared"]
    Domain --> DomainShared
```

- `Domain.Shared`：各层共用的枚举、常量和本地化文本
- `Domain`：配置、录制、弹幕、房间和账号的模型与规则，以及需要外部实现的端口（直播平台、文件与磁盘、媒体处理、更新检查）
- `Application.Contracts`：界面调用的应用服务接口和 DTO
- `Application`：用例编排，只依赖领域端口，不直接使用 `BilibiliLive` 和 `MediaToolkit`
- `Infrastructure`：领域端口的实现，包括哔哩哔哩接口、直播流写盘、弹幕文件、FFmpeg、配置读写和 HTTP 管道；不依赖 `Application`
- `ViewModels`：界面状态，只依赖 `Application.Contracts`
- `Views`：组合根和 Avalonia 界面，注册各层服务并提供平台服务
- `BilibiliLive`：直播间 API、扫码登录、弹幕和直播流读取
- `MediaToolkit`：FFmpeg 调用，FLV、MPEG-TS、fMP4 的解析与按关键帧切分，fMP4 转 MP4，FLV 音视频分离
