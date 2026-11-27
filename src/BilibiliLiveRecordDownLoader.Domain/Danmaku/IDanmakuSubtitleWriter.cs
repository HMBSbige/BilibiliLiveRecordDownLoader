namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

public interface IDanmakuSubtitleWriter
{
	// resolution 为 null 时按 1080p 排版；labels 为 null 时不显示醒目留言、礼物和上舰
	Task WriteAsync(string path, IEnumerable<DanmakuRecord> records, VideoResolution? resolution, DanmakuSubtitleLabels? labels);
}
