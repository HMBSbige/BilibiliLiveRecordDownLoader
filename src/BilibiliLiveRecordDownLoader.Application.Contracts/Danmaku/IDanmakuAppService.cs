namespace BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;

public interface IDanmakuAppService
{
	// 房间不存在时为 null
	IDanmakuFeed? TrySubscribe(long roomId);

	// 文件被截断时返回出错之前的部分，IsComplete 为 false
	// 文件不存在、读不了或不是 XML 时抛 UserFriendlyException
	Task<DanmakuFileDto> OpenFileAsync(string path, CancellationToken cancellationToken = default);

	// 不是本程序写的文件、文件正在录制、被其他程序独占或没有权限时抛 UserFriendlyException，原文件不变
	Task<DanmakuOffsetResult> ChangeOffsetAsync(string path, TimeSpan offset, CancellationToken cancellationToken = default);

	// 找不到同主干的视频时抛 UserFriendlyException；找不到 FFmpeg 时抛 MediaFailureException，原因是 MediaFailure.FFmpegNotFound
	Task<string> QueueHighlightExportAsync(string danmakuPath, DanmakuHighlightDto highlight, CancellationToken cancellationToken = default);
}
