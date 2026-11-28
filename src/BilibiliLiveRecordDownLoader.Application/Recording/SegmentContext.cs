namespace BilibiliLiveRecordDownLoader.Application.Recording;

/// <summary>
/// 一段录像结束时取得的设置，后处理按它进行
/// </summary>
/// <param name="GetStreamer">主播名到处理时才读：等写盘端关闭的这段时间里房间信息可能更新</param>
internal sealed record SegmentContext(RecordingProfile Recording, DanmakuProfile Danmaku, Func<string> GetStreamer);
