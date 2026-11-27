namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public interface IRecordingTimeline
{
	// timestamp 取自 TimeProvider.GetTimestamp()；归属还没确定时等到确定，返回 null 表示这一刻没有对应的录制文件
	ValueTask<TimelinePosition?> PlaceAsync(long timestamp, CancellationToken cancellationToken);

	VideoResolution? GetResolution(string path);

	TimeSpan? GetDuration(string path);
}
