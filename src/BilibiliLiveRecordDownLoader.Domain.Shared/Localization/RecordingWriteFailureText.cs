using BilibiliLiveRecordDownLoader.Domain.Shared.Recording;

namespace BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

public static class RecordingWriteFailureText
{
	extension(RecordingWriteFailure failure)
	{
		// 写盘失败的通知不在界面线程上生成，数字要按 AppLanguage.FormatCulture 格式化
		public string DisplayText => failure switch
		{
			RecordingWriteFailure.SystemError error => error.Message,
			RecordingWriteFailure.DrainTimedOut timedOut => AppLanguage.Current.RecordingWriteDrainTimedOut.ToString(timedOut.Timeout.TotalSeconds.ToString("0.#", AppLanguage.FormatCulture)),
			RecordingWriteFailure.StalledOnStop stalled => AppLanguage.Current.RecordingWriteStalledOnStop.ToString(stalled.PendingMiB.ToString(AppLanguage.FormatCulture))
		};
	}
}
