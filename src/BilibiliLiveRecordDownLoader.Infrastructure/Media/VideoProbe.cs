namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal sealed class VideoProbe : IVideoProbe
{
	public async Task<VideoResolution?> ReadResolutionAsync(string path, CancellationToken cancellationToken)
	{
		return await MediaToolkit.VideoResolutionProbe.ReadAsync(path, cancellationToken) is { } resolution ? resolution.ToDomain() : null;
	}
}
