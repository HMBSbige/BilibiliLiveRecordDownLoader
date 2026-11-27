namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public static class RecordingRetention
{
	// 刚开始录就失败的尝试只留下容器头和零星几个分片，转封装也得不到可看的内容
	public const long MinimumLength = 64 << 10;

	public static bool IsWorthKeeping(long length)
	{
		return length >= MinimumLength;
	}
}
