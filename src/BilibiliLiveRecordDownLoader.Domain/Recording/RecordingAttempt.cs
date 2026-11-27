namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public sealed record RecordingAttempt(StreamCandidate Candidate, Uri Endpoint, QualityRestriction? Restriction, TimeSpan ActiveDuration, RecordingEnd End)
{
	// 远长于 FLV 关键帧间隔和 HLS 分片时长
	public static readonly TimeSpan QuickFailureThreshold = TimeSpan.FromSeconds(30);

	// ActiveDuration 只计到最后一次收到数据
	public bool IsSustained => ActiveDuration >= QuickFailureThreshold;

	// HLS 换时间线是正常分段，不是线路故障
	public bool IsQuickFailure => !IsSustained && End is not RecordingEnd.Completed { Reason: StreamEndReason.Discontinuity };

	// 磁盘卡住时网络端照样能收满缓冲，所以写盘失败时看的是写盘端最后一次写出离开始有多久
	public bool HasDiskWorked => End is not RecordingEnd.WriteFailed failed || failed.WrittenDuration >= QuickFailureThreshold;
}

public closed record RecordingEnd
{
	public sealed record Completed(StreamEndReason Reason) : RecordingEnd;

	public sealed record Idle(TimeSpan Timeout) : RecordingEnd;

	public sealed record Faulted(Exception Exception) : RecordingEnd;

	public sealed record WriteFailed(RecordingWriteException Exception, TimeSpan WrittenDuration) : RecordingEnd;
}
