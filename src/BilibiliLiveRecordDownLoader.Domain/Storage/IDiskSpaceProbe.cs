namespace BilibiliLiveRecordDownLoader.Domain.Storage;

public interface IDiskSpaceProbe
{
	DiskSpace? GetDiskSpace(string path);
}
