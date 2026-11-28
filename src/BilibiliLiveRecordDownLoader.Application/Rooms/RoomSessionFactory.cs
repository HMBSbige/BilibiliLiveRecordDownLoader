namespace BilibiliLiveRecordDownLoader.Application.Rooms;

internal sealed record RoomSessionServices
(
	ILiveRoomApi RoomApi,
	IDanmakuSource DanmakuSource,
	LiveRecorder Recorder,
	RecordingPostProcessor PostProcessor,
	RoomDanmakuFactory DanmakuFactory,
	LowDiskSpaceMonitor DiskSpaceMonitor,
	INotificationService Notifications,
	IAppConfigReader ConfigReader,
	TimeProvider TimeProvider,
	Random Random,
	ILogger<RoomSession> Logger
);

internal sealed class RoomSessionFactory(ILiveRoomApi roomApi, IDanmakuSource danmakuSource, LiveRecorder recorder, RecordingPostProcessor postProcessor, RoomDanmakuFactory danmakuFactory, LowDiskSpaceMonitor diskSpaceMonitor, INotificationService notifications, IAppConfigReader configReader, TimeProvider timeProvider, ILogger<RoomSession> logger)
{
	private readonly RoomSessionServices _services = new(roomApi, danmakuSource, recorder, postProcessor, danmakuFactory, diskSpaceMonitor, notifications, configReader, timeProvider, Random.Shared, logger);

	public RoomSession Create(RoomConfig settings, Action onChanged)
	{
		return new RoomSession(settings, _services, onChanged);
	}
}
