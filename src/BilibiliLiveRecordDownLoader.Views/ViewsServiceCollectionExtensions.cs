using BilibiliLiveRecordDownLoader.Application;
using BilibiliLiveRecordDownLoader.Infrastructure;

namespace BilibiliLiveRecordDownLoader.Views;

public static class ViewsServiceCollectionExtensions
{
	public static IServiceCollection AddViews(this IServiceCollection services, AppStartupOptions startupOptions, ILogStore logStore)
	{
		services.AddInfrastructure();
		services.AddApplication();
		services.AddViewModels();

		// 不传实例时容器释放走 Log.CloseAndFlush，与崩溃、关闭超时时的刷新合起来只释放一次
		services.AddLogging(static logging => logging.AddSerilog(dispose: true));
		services.TryAddSingleton(logStore);

		services.TryAddSingleton(startupOptions);
		services.TryAddSingleton<ApplicationShell>();
		services.TryAddSingleton<IApplicationShell>(static provider => provider.GetRequiredService<ApplicationShell>());
		services.TryAddSingleton<INotificationService, NotificationService>();
		services.TryAddSingleton<ILauncherService, LauncherService>();
		services.TryAddSingleton<IStoragePickerService, StoragePickerService>();
		services.TryAddSingleton<IThemeService, ThemeService>();
		services.TryAddSingleton<ISystemLanguageService, SystemLanguageService>();
		services.TryAddSingleton<IAutoStartService, AutoStartService>();
		services.TryAddSingleton<NotificationExceptionHandler>();
		services.TryAddSingleton<GlobalExceptionHandler>();

		return services;
	}
}
