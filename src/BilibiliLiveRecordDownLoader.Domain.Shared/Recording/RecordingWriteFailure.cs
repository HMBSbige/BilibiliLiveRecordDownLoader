namespace BilibiliLiveRecordDownLoader.Domain.Shared.Recording;

// 录像写不进磁盘的原因；显示时才按当时的语言生成文本
public closed record RecordingWriteFailure
{
	// Message 是系统给出的错误消息原文
	public sealed record SystemError(string Message) : RecordingWriteFailure;

	public sealed record DrainTimedOut(TimeSpan Timeout) : RecordingWriteFailure;

	// 停止时还有 PendingMiB 的数据在等待写盘
	public sealed record StalledOnStop(int PendingMiB) : RecordingWriteFailure;
}
