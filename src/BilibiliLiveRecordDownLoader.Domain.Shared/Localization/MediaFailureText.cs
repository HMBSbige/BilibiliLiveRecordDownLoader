using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

public static class MediaFailureText
{
	extension(MediaFailure failure)
	{
		// 任务在后台失败时也用它生成异常消息，数字要按 AppLanguage.FormatCulture 格式化
		public string DisplayText => failure switch
		{
			MediaFailure.FFmpegFailed failed => AppLanguage.Current.FFmpegFailed.ToString(failed.ExitCode.ToString(AppLanguage.FormatCulture), failed.LastMessage),
			MediaFailure.NotFlvFile notFlv => AppLanguage.Current.NotFlvFile.ToString(notFlv.FileName),
			MediaFailure.FlvNoSupportedTracks noTracks => AppLanguage.Current.FlvNoSupportedTracks.ToString(noTracks.FileName),
			MediaFailure.FlvRepairUnsupportedCodec unsupported => AppLanguage.Current.FlvRepairUnsupportedCodec.ToString(unsupported.FileName),
			MediaFailure.FFmpegNotFound => AppLanguage.Current.FFmpegNotFound
		};
	}
}
