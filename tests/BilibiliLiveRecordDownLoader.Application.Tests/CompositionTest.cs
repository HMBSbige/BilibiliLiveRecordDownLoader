using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Accounts;
using BilibiliLiveRecordDownLoader.ViewModels;
using BilibiliLiveRecordDownLoader.ViewModels.Logs;
using BilibiliLiveRecordDownLoader.ViewModels.Platform;
using BilibiliLiveRecordDownLoader.Views;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Primitives.Signals;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests;

// 组合根按同样的顺序注册三层，界面层只补平台服务；任何一层少注册了依赖，启动时才会在解析时失败
public sealed class CompositionTest
{
	[Test]
	public async Task EveryRegisteredServiceCanBeConstructedAsync()
	{
		await Assert.That(() =>
		{
			using ServiceProvider provider = CreateServices().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
		}).ThrowsNothing();
	}

	// 只检查构造关系，不解析服务，测试里不会建出任何 Avalonia 对象
	[Test]
	public async Task EveryServiceRegisteredByTheViewsCanBeConstructedAsync()
	{
		ServiceCollection services = new();
		services.AddViews(new AppStartupOptions(false), new LogStoreStub());

		await Assert.That(() =>
		{
			using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
		}).ThrowsNothing();
	}

	// 用工厂注册的端口不在构建时检查
	[Test]
	[Arguments(typeof(ILiveRoomApi))]
	[Arguments(typeof(IStreamCandidateApi))]
	[Arguments(typeof(ILiveAccountApi))]
	[Arguments(typeof(IDanmakuSource))]
	[Arguments(typeof(ILiveStreamOpener))]
	[Arguments(typeof(IAppConfigReader))]
	[Arguments(typeof(IAppConfigWriter))]
	public async Task DomainPortsResolveAsync(Type port)
	{
		await using ServiceProvider provider = CreateServices().BuildServiceProvider();

		await Assert.That(() => provider.GetRequiredService(port)).ThrowsNothing();
	}

	// 分成两份时，读的一方看不到写入的修改
	[Test]
	public async Task ConfigIsReadAndWrittenThroughOneInstanceAsync()
	{
		await using ServiceProvider provider = CreateServices().BuildServiceProvider();

		await Assert.That(provider.GetRequiredService<IAppConfigReader>()).IsSameReferenceAs(provider.GetRequiredService<IAppConfigWriter>());
	}

	private static ServiceCollection CreateServices()
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddInfrastructure();
		services.AddApplication();
		services.AddViewModels();

		services.AddSingleton<INotificationService, RecordingNotifications>();
		services.AddSingleton<IAutoStartService, UnsupportedAutoStart>();
		services.AddSingleton<PlatformStub>();
		services.AddSingleton<ILauncherService>(static provider => provider.GetRequiredService<PlatformStub>());
		services.AddSingleton<IStoragePickerService>(static provider => provider.GetRequiredService<PlatformStub>());
		services.AddSingleton<IApplicationShell, ShellStub>();
		services.AddSingleton<ILogStore, LogStoreStub>();
		services.AddSingleton<SystemStub>();
		services.AddSingleton<IThemeService>(static provider => provider.GetRequiredService<SystemStub>());
		services.AddSingleton<ILanguageService>(static provider => provider.GetRequiredService<SystemStub>());

		return services;
	}

	private sealed class ShellStub : IApplicationShell
	{
		public bool StartMinimized => false;

		public void ShowMainWindow()
		{
		}

		public void BeginShutdown()
		{
		}

		public void Shutdown()
		{
		}
	}

	private sealed class LogStoreStub : ILogStore
	{
		public long Version => 0;

		public IReadOnlyList<LogEntry> GetEntries()
		{
			return [];
		}
	}

	private sealed class SystemStub : IThemeService, ILanguageService
	{
		public IObservable<string> PreferredLanguage { get; } = Signal.Return(string.Empty);

		public void Apply(AppTheme theme)
		{
		}

		public void Apply(CultureInfo uiCulture, CultureInfo formatCulture)
		{
		}
	}
}
