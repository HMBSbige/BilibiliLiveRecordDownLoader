namespace BilibiliLiveRecordDownLoader.Domain.Shared.Media;

// 转封装和剪辑失败的原因；文本由 DisplayText 按当前语言生成，切换语言后跟着变
public closed record MediaFailure
{
	// LastMessage 是 FFmpeg 最后几行输出的原文
	public sealed record FFmpegFailed(int ExitCode, string LastMessage) : MediaFailure;

	public sealed record NotFlvFile(string FileName) : MediaFailure;

	public sealed record FlvNoSupportedTracks(string FileName) : MediaFailure;

	public sealed record FlvRepairUnsupportedCodec(string FileName) : MediaFailure;

	// 找不到 FFmpeg 时任务不会入队，所以只出现在提交剪辑失败时，任务列表不会见到它
	public sealed record FFmpegNotFound : MediaFailure;
}
