namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public enum StreamEndReason
{
	EndOfStream,

	// 换了时间线或初始化分片，后续内容应写进新文件
	Discontinuity
}
