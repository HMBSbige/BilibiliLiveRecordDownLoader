namespace BilibiliLiveRecordDownLoader.Views.Infrastructure;

public static class AppBuilderExtensions
{
	public static AppBuilder UseBilibiliLiveRecordDownLoader(this AppBuilder builder, AppStartupOptions startupOptions)
	{
		LogStoreSink logStore = AppLogging.Configure();

		return builder.UseReactiveUIWithMicrosoftDependencyResolver
		(
			services =>
			{
				AppLocator.CurrentMutable.UseSerilogFullLogger(Log.Logger);
				services.AddViews(startupOptions, logStore);
			},
			withResolver: static provider =>
			{
				ArgumentNullException.ThrowIfNull(provider);
				provider.GetRequiredService<GlobalExceptionHandler>().Install();
				provider.GetRequiredService<NotificationExceptionHandler>().Install();
			},
			withReactiveUIBuilder: static rxBuilder => rxBuilder.WithExceptionHandler(NotificationExceptionHandler.ExceptionSignal)
		);
	}
}
