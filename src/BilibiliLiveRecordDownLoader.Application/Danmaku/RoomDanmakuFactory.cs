namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

internal sealed class RoomDanmakuFactory(IDanmakuFileStore files, IRecordingFileSystem fileSystem, TimeProvider timeProvider)
{
	public RoomDanmaku Create(long roomId, ILogger roomLogger, Action onChanged)
	{
		return new RoomDanmaku(roomId, files, fileSystem, timeProvider, roomLogger, onChanged);
	}
}
