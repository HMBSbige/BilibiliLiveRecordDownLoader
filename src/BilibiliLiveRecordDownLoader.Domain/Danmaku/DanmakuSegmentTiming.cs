namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

/// <summary>
/// 跟着视频分段写的弹幕文件里的时间；记录的时间是画面上的位置，写进文件时再加上偏移
/// </summary>
public static class DanmakuSegmentTiming
{
	// 写入者会加上偏移，画面的开头和末尾要先减去偏移，写进文件时才对得上
	public static TimeSpan FromFileTime(TimeSpan time, TimeSpan offset)
	{
		return time - offset;
	}

	// 按加上偏移的时间和 end 比，否则正偏移会把段尾的弹幕写到画面结束之后；end 为 null 时全部写出
	// 按接收顺序取前缀：时间轴重新对齐时位置可能比前一条早零点几秒，读的一方都会按时间排序
	public static int CountWritable(IReadOnlyList<DanmakuRecord> ahead, TimeSpan offset, TimeSpan? end)
	{
		int count = 0;

		while (count < ahead.Count && (end is not { } value || ahead[count].Time + offset <= value))
		{
			++count;
		}

		return count;
	}

	// end 是这一段的时长
	public static DanmakuRecord ToNextSegment(DanmakuRecord record, TimeSpan end)
	{
		return record.Shift(-end);
	}

	// 没有给出结束时刻的缺口到文件已知的末尾：画面的末尾和最后一条记录中较晚的；读不到画面的时长时到最后一条记录
	public static TimeSpan GetGapEnd(TimeSpan? duration, TimeSpan offset, TimeSpan lastTime)
	{
		return duration is { } value && FromFileTime(value, offset) is var last && last > lastTime ? last : lastTime;
	}
}
