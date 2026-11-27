namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// 单元指相邻两个切分点之间的数据；只在单元开头换文件
public static class SplitDecision
{
	// 不分段时不必等单元收完
	public static bool ShouldHoldUnits(RecordingSplitPolicy policy)
	{
		return policy is not { Split: RecordingSplit.None, OnTitleChange: false };
	}

	// 当前这一段已有媒体数据时才调用；segmentDuration 从这一段开头算到这个单元开头
	// 攒不下的单元总长未知，只能保守地从它开头换文件；收流结束时把最后半个单元切出去只会得到一个太短的文件，只有放不下才切
	public static SplitReason? Decide(RecordingSplitPolicy policy, long segmentLength, TimeSpan segmentDuration, int unitLength, bool isTitleChanged, SplitUnitEnd end)
	{
		SplitReason? reason = policy.Split switch
		{
			RecordingSplit.BySize size when end is SplitUnitEnd.Overflow || segmentLength + unitLength > size.MaxBytes => SplitReason.Size,
			RecordingSplit.ByDuration duration when end is not SplitUnitEnd.StreamEnd && segmentDuration >= duration.Duration => SplitReason.Duration,
			RecordingSplit.None or RecordingSplit.BySize or RecordingSplit.ByDuration => null
		};

		return reason ?? (isTitleChanged && policy.OnTitleChange && end is not SplitUnitEnd.StreamEnd ? SplitReason.Title : null);
	}
}
