using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Domain.Shared.Media;

// 转封装和剪辑任务执行中失败的原因；没有加入任务队列的原因是 MediaToolFailure
public closed record MediaFailure : ILocalizedFailure
{
	// LastMessage 是 FFmpeg 最后几行输出的原文
	public sealed record FFmpegFailed(int ExitCode, string LastMessage) : MediaFailure;

	public sealed record NotFlvFile(string FileName) : MediaFailure;

	public sealed record FlvNoSupportedTracks(string FileName) : MediaFailure;

	public sealed record FlvRepairUnsupportedCodec(string FileName) : MediaFailure;

	public string DisplayText => this switch
	{
		FFmpegFailed failed => AppLanguage.Current.FFmpegFailed.ToString(failed.ExitCode.ToString(AppLanguage.FormatCulture), failed.LastMessage),
		NotFlvFile notFlv => AppLanguage.Current.NotFlvFile.ToString(notFlv.FileName),
		FlvNoSupportedTracks noTracks => AppLanguage.Current.FlvNoSupportedTracks.ToString(noTracks.FileName),
		FlvRepairUnsupportedCodec unsupported => AppLanguage.Current.FlvRepairUnsupportedCodec.ToString(unsupported.FileName)
	};
}
