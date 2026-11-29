using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Domain.Shared.Recording;

public closed record RecordingWriteFailure : ILocalizedFailure
{
	// Message 是系统给出的错误消息原文
	public sealed record SystemError(string Message) : RecordingWriteFailure;

	public sealed record DrainTimedOut(TimeSpan Timeout) : RecordingWriteFailure;

	// 停止时还有 PendingMiB 的数据在等待写盘
	public sealed record StalledOnStop(int PendingMiB) : RecordingWriteFailure;

	public string DisplayText => this switch
	{
		SystemError error => error.Message,
		DrainTimedOut timedOut => AppLanguage.Current.RecordingWriteDrainTimedOut.ToString(timedOut.Timeout.TotalSeconds.ToString("0.#", AppLanguage.FormatCulture)),
		StalledOnStop stalled => AppLanguage.Current.RecordingWriteStalledOnStop.ToString(stalled.PendingMiB.ToString(AppLanguage.FormatCulture))
	};
}
