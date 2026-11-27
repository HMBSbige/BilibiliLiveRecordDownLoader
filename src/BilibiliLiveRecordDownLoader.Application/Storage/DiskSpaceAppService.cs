namespace BilibiliLiveRecordDownLoader.Application.Storage;

internal sealed class DiskSpaceAppService(IDiskSpaceProbe probe) : IDiskSpaceService
{
	public DiskSpaceInfo? GetDiskSpace(string path)
	{
		return probe.GetDiskSpace(path) is { } space ? new DiskSpaceInfo(space.TotalBytes, space.AvailableBytes) : null;
	}
}
