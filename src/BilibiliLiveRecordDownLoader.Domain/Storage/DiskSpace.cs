namespace BilibiliLiveRecordDownLoader.Domain.Storage;

public sealed record DiskSpace(long TotalBytes, long AvailableBytes)
{
	public bool IsLow => AvailableBytes < StorageConsts.LowDiskSpaceThreshold;
}
