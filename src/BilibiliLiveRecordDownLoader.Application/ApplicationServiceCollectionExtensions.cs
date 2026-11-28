namespace BilibiliLiveRecordDownLoader.Application;

public static class ApplicationServiceCollectionExtensions
{
	public static IServiceCollection AddApplication(this IServiceCollection services)
	{
		services.TryAddSingleton(TimeProvider.System);

		services.TryAddSingleton<IDiskSpaceService, DiskSpaceAppService>();
		services.TryAddSingleton<LowDiskSpaceMonitor>();
		services.TryAddSingleton<IUpdateAppService, UpdateAppService>();
		services.TryAddSingleton<IAccountAppService, AccountAppService>();
		services.TryAddSingleton<ISettingsAppService, SettingsAppService>();

		services.TryAddSingleton<BackgroundTaskAppService>();
		services.TryAddSingleton<IBackgroundTaskAppService>(static provider => provider.GetRequiredService<BackgroundTaskAppService>());
		services.TryAddSingleton<MediaToolAppService>();
		services.TryAddSingleton<IMediaToolAppService>(static provider => provider.GetRequiredService<MediaToolAppService>());
		services.TryAddSingleton<IRecordingRemuxQueue>(static provider => provider.GetRequiredService<MediaToolAppService>());

		services.TryAddSingleton<LiveRecorder>();
		services.TryAddSingleton<RecordingPostProcessor>();
		services.TryAddSingleton<RoomDanmakuFactory>();
		services.TryAddSingleton<RoomSessionFactory>();
		services.TryAddSingleton<RoomAppService>();
		services.TryAddSingleton<IRoomAppService>(static provider => provider.GetRequiredService<RoomAppService>());
		services.TryAddSingleton<IRoomDanmakuRegistry>(static provider => provider.GetRequiredService<RoomAppService>());
		services.TryAddSingleton<IDanmakuAppService, DanmakuAppService>();

		services.TryAddSingleton<IAppLifecycleService, AppLifecycleService>();

		return services;
	}
}
