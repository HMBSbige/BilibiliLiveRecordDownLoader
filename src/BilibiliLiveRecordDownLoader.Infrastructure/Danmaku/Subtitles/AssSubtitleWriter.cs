namespace BilibiliLiveRecordDownLoader.Infrastructure.Danmaku.Subtitles;

internal sealed class AssSubtitleWriter : IDanmakuSubtitleWriter
{
	public Task WriteAsync(string path, IEnumerable<DanmakuRecord> records, VideoResolution? resolution, DanmakuSubtitleLabels? labels)
	{
		return DanmakuAssGenerator.WriteFileAsync(path, records, resolution, labels);
	}
}
