namespace BilibiliLiveRecordDownLoader.Application.Rooms;

internal sealed record RoomSessionServices
(
	ILiveRoomApi RoomApi,
	Func<long, DanmakuReceiveOptions, CancellationToken, IAsyncEnumerable<DanmakuMessage>> ReceiveDanmu,
	LiveRecorder Recorder,
	RecordingPostProcessor PostProcessor,
	IDanmakuFileStore DanmakuFiles,
	IRecordingFileSystem FileSystem,
	LowDiskSpaceMonitor DiskSpaceMonitor,
	INotificationService Notifications,
	IAppConfigManager ConfigManager,
	TimeProvider TimeProvider,
	ILogger<RoomSession> Logger
);

internal sealed class RoomSessionFactory(ILiveRoomApi roomApi, IDanmakuSource danmakuSource, LiveRecorder recorder, RecordingPostProcessor postProcessor, IDanmakuFileStore danmakuFiles, IRecordingFileSystem fileSystem, LowDiskSpaceMonitor diskSpaceMonitor, INotificationService notifications, IAppConfigManager configManager, TimeProvider timeProvider, ILogger<RoomSession> logger)
{
	private readonly RoomSessionServices _services = new(roomApi, danmakuSource.ReceiveAsync, recorder, postProcessor, danmakuFiles, fileSystem, diskSpaceMonitor, notifications, configManager, timeProvider, logger);

	public RoomSession Create(RoomConfig settings, Action onChanged)
	{
		return new RoomSession(settings, _services, onChanged);
	}
}
