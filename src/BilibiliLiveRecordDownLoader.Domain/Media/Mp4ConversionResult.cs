namespace BilibiliLiveRecordDownLoader.Domain.Media;

public closed record Mp4ConversionResult
{
	// RetimedSamples 是解码时间往回走、推到上一个样本之后的样本数
	public sealed record Converted(long WrittenBytes, long DroppedSamples, long RetimedSamples) : Mp4ConversionResult;

	public sealed record AlreadyPlain : Mp4ConversionResult;

	// 文件仍是能播放的分片 MP4
	public sealed record Rejected(string Reason) : Mp4ConversionResult;
}
