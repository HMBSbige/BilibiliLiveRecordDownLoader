namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 直接读文件头，不需要 FFmpeg
public interface IVideoProbe
{
	Task<VideoResolution?> ReadResolutionAsync(string path, CancellationToken cancellationToken);
}
