namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class DanmakuSegmentTimingTest
{
	private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
	private static readonly TimeSpan SegmentEnd = TimeSpan.FromSeconds(10);
	private static readonly DateTimeOffset SentAt = new(2024, 5, 6, 20, 0, 0, TimeSpan.FromHours(8));

	[Test]
	public async Task WithAPositiveOffsetRecordsUpToTheSegmentEndAreWritableAsync()
	{
		// 加上偏移后依次是 3.5 秒、正好段尾、段尾之后一个刻度
		DanmakuRecord[] ahead = [Comment(Seconds(1)), Comment(Seconds(7.5)), Comment(Seconds(7.5) + Tick)];

		int count = DanmakuSegmentTiming.CountWritable(ahead, Seconds(2.5), SegmentEnd);

		await Assert.That(count).IsEqualTo(2);
	}

	[Test]
	public async Task WithANegativeOffsetRecordsPastTheSegmentEndAreWritableAsync()
	{
		// 加上偏移后依次是 8.5 秒、正好段尾、段尾之后一个刻度
		DanmakuRecord[] ahead = [Comment(Seconds(10)), Comment(Seconds(11.5)), Comment(Seconds(11.5) + Tick)];

		int count = DanmakuSegmentTiming.CountWritable(ahead, Seconds(-1.5), SegmentEnd);

		await Assert.That(count).IsEqualTo(2);
	}

	[Test]
	public async Task OnlyThePrefixInReceiveOrderIsWritableAsync()
	{
		DanmakuRecord[] ahead = [Comment(Seconds(1)), Comment(Seconds(11)), Comment(Seconds(2))];

		int count = DanmakuSegmentTiming.CountWritable(ahead, TimeSpan.Zero, SegmentEnd);

		await Assert.That(count).IsEqualTo(1);
	}

	[Test]
	public async Task EverythingIsWritableWithoutAnEndAsync()
	{
		DanmakuRecord[] ahead = [Comment(Seconds(1)), Comment(Seconds(1000))];

		int count = DanmakuSegmentTiming.CountWritable(ahead, Seconds(2.5), null);

		await Assert.That(count).IsEqualTo(2);
	}

	[Test]
	public async Task ARecordPastTheSegmentEndMovesToTheNextSegmentAsync()
	{
		using (Assert.Multiple())
		{
			await Assert.That(DanmakuSegmentTiming.ToNextSegment(Comment(Seconds(12)), SegmentEnd)).IsEqualTo(Comment(Seconds(2)));
			await Assert.That(DanmakuSegmentTiming.ToNextSegment(new DanmakuRecord.Gap(Seconds(11), Seconds(13)), SegmentEnd)).IsEqualTo(new DanmakuRecord.Gap(Seconds(1), Seconds(3)));
		}
	}

	[Test]
	[Arguments(2.5, 3.0, 7.5, DisplayName = "正偏移：画面末尾往前推")]
	[Arguments(-1.5, 3.0, 11.5, DisplayName = "负偏移：画面末尾往后推")]
	[Arguments(2.5, 9.0, 9.0, DisplayName = "最后一条记录更晚时到最后一条")]
	public async Task AGapWithoutAnEndLastsToTheLaterOfTheFrameEndAndTheLastRecordAsync(double offset, double lastTime, double expected)
	{
		await Assert.That(DanmakuSegmentTiming.GetGapEnd(SegmentEnd, Seconds(offset), Seconds(lastTime))).IsEqualTo(Seconds(expected));
	}

	[Test]
	public async Task AGapWithoutAnEndLastsToTheLastRecordWhenTheDurationIsUnknownAsync()
	{
		await Assert.That(DanmakuSegmentTiming.GetGapEnd(null, Seconds(-5), Seconds(3))).IsEqualTo(Seconds(3));
	}

	private static TimeSpan Seconds(double seconds)
	{
		return TimeSpan.FromSeconds(seconds);
	}

	private static DanmakuRecord.Comment Comment(TimeSpan time)
	{
		return new DanmakuRecord.Comment(time, 1, 25, 0xFFFFFF, SentAt, 0, "观众", "弹幕", 0);
	}
}
