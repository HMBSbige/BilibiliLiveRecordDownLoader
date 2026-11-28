namespace BilibiliLiveRecordDownLoader.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
	public static IServiceCollection AddInfrastructure(this IServiceCollection services)
	{
		services.AddAppConfiguration();
		services.AddBilibiliHttpClients();

		services.TryAddSingleton<IRecordingFileSystem, RecordingFileSystem>();
		services.TryAddSingleton<IDiskSpaceProbe, DiskSpaceProbe>();
		services.TryAddSingleton<IDanmakuFileStore, DanmakuFileStore>();
		services.TryAddSingleton<IDanmakuSubtitleWriter, AssSubtitleWriter>();
		services.TryAddSingleton<IFFmpegTools, FFmpegMediaProcessor>();
		services.TryAddSingleton<IMp4Converter, Mp4Converter>();
		services.TryAddSingleton<IVideoProbe, VideoProbe>();
		services.TryAddSingleton<IUpdateChecker, GitHubUpdateChecker>();
		services.TryAddSingleton<BilibiliLivePlatform>();
		services.TryAddSingleton<ILiveRoomApi>(static provider => provider.GetRequiredService<BilibiliLivePlatform>());
		services.TryAddSingleton<IStreamCandidateApi>(static provider => provider.GetRequiredService<BilibiliLivePlatform>());
		services.TryAddSingleton<ILiveAccountApi>(static provider => provider.GetRequiredService<BilibiliLivePlatform>());
		services.TryAddSingleton<ILiveStreamOpener, BilibiliLiveStreamOpener>();
		services.TryAddSingleton<IDanmakuSource, BilibiliDanmakuSource>();

		return services;
	}
}
