using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;
using BilibiliLiveRecordDownLoader.Application.Contracts.Lifecycle;
using BilibiliLiveRecordDownLoader.Application.Contracts.Media;
using BilibiliLiveRecordDownLoader.Application.Contracts.Storage;
using BilibiliLiveRecordDownLoader.Application.Contracts.Updates;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.ViewModels;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using BilibiliLiveRecordDownLoader.ViewModels.Logs;
using BilibiliLiveRecordDownLoader.ViewModels.Platform;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Input;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class MainWindowViewModelTest
{
	private static readonly string[] MonitoringEvents = [FakeRoomAppService.ReadEvent, IdleTasks.ReadEvent, FakeLogStore.ReadEvent];

	[Test]
	public async Task ExitStopsAcceptingActivationsFirstAndShutsDownEvenIfStoppingFailsAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		InvalidOperationException failure = new("stop failed");
		await using ServiceProvider services = CreateServices(events, new Setup { StopFailure = failure });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
		Task<Exception> thrown = viewModel.ExitCommand.ThrownExceptions.FirstAsync(cancellationToken);

		((ICommand)viewModel.ExitCommand).Execute(null);

		using (Assert.Multiple())
		{
			await Assert.That(await thrown).IsSameReferenceAs(failure);
			await Assert.That(events).IsEquivalentTo(["BeginShutdown", "Stop", "Shutdown"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ExitWhileRecordingClosesTheOpenDialogBeforeAskingAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		await using ServiceProvider services = CreateServices(events, new Setup { IsRecording = true });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
		Task<bool> editing = viewModel.Dialogs.ShowAsync(new TestDialog());
		Task<ConfirmDialogViewModel> confirmation = viewModel.Dialogs.WhenChanged(static dialogs => dialogs.Current).OfType<ConfirmDialogViewModel>().FirstAsync(cancellationToken);

		Task exiting = viewModel.ExitCommand.Execute().ToTask(cancellationToken);
		ConfirmDialogViewModel dialog = await confirmation;
		(string Title, string Message, string Confirm) shown = (dialog.Title, dialog.Message, dialog.ConfirmText);
		dialog.Dismiss();
		await exiting;

		using (Assert.Multiple())
		{
			await Assert.That(shown).IsEqualTo((AppLanguage.Current.ExitConfirmTitle, AppLanguage.Current.ExitConfirmMessage, AppLanguage.Current.Exit));
			await Assert.That(await editing.WaitAsync(cancellationToken)).IsFalse();
			await Assert.That(events).IsEquivalentTo(["ShowMainWindow"]);
		}
	}

	[Test]
	public async Task ExitWhileADialogIsSubmittingLeavesItOpenAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		await using ServiceProvider services = CreateServices(events, new Setup { IsRecording = true });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
		TestDialog submitting = new(isBusy: true);
		_ = viewModel.Dialogs.ShowAsync(submitting);

		await viewModel.ExitCommand.Execute().ToTask(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(viewModel.Dialogs.Current).IsSameReferenceAs(submitting);
			await Assert.That(events).IsEquivalentTo(["ShowMainWindow"]);
		}
	}

	[Test]
	public async Task LoggingInFromTheFollowedRoomImportOpensTheAccountPageAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		await using ServiceProvider services = CreateServices(events, new Setup());
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
		Task<DialogViewModel?> opened = viewModel.Dialogs.WhenChanged(static dialogs => dialogs.Current).Keep(static dialog => dialog is FollowedRoomImportViewModel).FirstAsync(cancellationToken);

		Task importing = viewModel.Rooms.ImportFollowedRoomsCommand.Execute().ToTask(cancellationToken);
		FollowedRoomImportViewModel dialog = await opened as FollowedRoomImportViewModel ?? throw new InvalidOperationException("The import dialog did not open.");
		((ICommand)dialog.LoginCommand).Execute(null);
		await importing;

		await Assert.That(viewModel.SelectedPageIndex).IsEqualTo((int)MainPage.Account);
	}

	[Test]
	public async Task ImportedLegacyAutoStartIsTakenOverBeforeTheSettingsPageReadsItAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		await using ServiceProvider services = CreateServices(events, new Setup { IsLegacyConfigImported = true });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();

		viewModel.RunStartupTasks();
		await TestWait.UntilAsync(() => events.Contains(FakeAutoStart.ReadEvent), "the settings page reads the auto start state", cancellationToken);

		string[] autoStart = [.. events.Where(static e => e is FakeAutoStart.TakeOverEvent or FakeAutoStart.ReadEvent)];
		await Assert.That(autoStart).IsEquivalentTo([FakeAutoStart.TakeOverEvent, FakeAutoStart.ReadEvent], CollectionOrdering.Matching);
	}

	[Test]
	public async Task RoomListGetsItsSettingsAfterTheAccountPageHasLoadedTheCookieAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		await using ServiceProvider services = CreateServices(events, new Setup { Cookie = "a=b", RoomSortOrder = RoomSortOrder.Name });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();
		TaskCompletionSource<string?> cookieWhenApplied = new(TaskCreationOptions.RunContinuationsAsynchronously);
		using IDisposable subscription = viewModel.Rooms.WhenChanged(static rooms => rooms.SortOrder).Skip(1).Subscribe(_ => cookieWhenApplied.TrySetResult(viewModel.Account.Cookie));

		viewModel.RunStartupTasks();

		await TestWait.ForAsync(cookieWhenApplied.Task, "the room list gets its settings", cancellationToken);

		await Assert.That(await cookieWhenApplied.Task).IsEqualTo("a=b");
	}

	[Test]
	public async Task MonitoringStartsAfterTheLifecycleHasStartedAsync(CancellationToken cancellationToken)
	{
		Events events = new();
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		await using ServiceProvider services = CreateServices(events, new Setup { Started = started.Task });
		MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();

		viewModel.RunStartupTasks();
		await TestWait.UntilAsync(() => events.Contains(FakeLifecycle.StartEvent), "the lifecycle starts", cancellationToken);
		started.SetResult();
		await TestWait.UntilAsync(() => MonitoringEvents.All(events.Contains), "the rooms, tasks and logs are monitored", cancellationToken);

		string[] firsts = [.. events.Distinct().Where(static e => e is FakeLifecycle.StartedEvent || MonitoringEvents.Contains(e))];
		await Assert.That(firsts[0]).IsEqualTo(FakeLifecycle.StartedEvent);
	}

	private static ServiceProvider CreateServices(Events events, Setup setup)
	{
		PlatformStub platform = new();
		SystemStub system = new();
		ServiceCollection services = new();
		services.AddViewModels();

		services.AddSingleton<IApplicationShell>(new FakeShell(events));
		services.AddSingleton<IAppLifecycleService>(new FakeLifecycle(events, setup.Started) { Failure = setup.StopFailure });
		services.AddSingleton<IAutoStartService>(new FakeAutoStart(events));
		services.AddSingleton<ISettingsAppService>(new SettingsAppService(new FakeConfigManager(AppConfig.CreateDefault() with { RoomSortOrder = setup.RoomSortOrder }) { IsLegacyConfigImported = setup.IsLegacyConfigImported }));
		services.AddSingleton<IAccountAppService>(new FakeAccountAppService(setup.Cookie));
		services.AddSingleton<IRoomAppService>(new FakeRoomAppService(events, setup.IsRecording));
		services.AddSingleton<IBackgroundTaskAppService>(new IdleTasks(events));
		services.AddSingleton<IDanmakuAppService>(new FakeDanmakuAppService());
		services.AddSingleton<IMediaToolAppService>(new NoFFmpeg());
		services.AddSingleton<IUpdateAppService>(new NoUpdate());
		services.AddSingleton<IDiskSpaceService>(new NoDiskSpace());
		services.AddSingleton<INotificationService>(new RecordingNotifications());
		services.AddSingleton<ILauncherService>(platform);
		services.AddSingleton<IStoragePickerService>(platform);
		services.AddSingleton<ILogStore>(new FakeLogStore(events));
		services.AddSingleton<IThemeService>(system);
		services.AddSingleton<ILanguageService>(system);

		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
	}

	private sealed class Events : ConcurrentQueue<string>;

	private sealed class Setup
	{
		public bool IsRecording { get; init; }

		public Exception? StopFailure { get; init; }

		public bool IsLegacyConfigImported { get; init; }

		public string? Cookie { get; init; }

		public RoomSortOrder RoomSortOrder { get; init; } = AppConfig.CreateDefault().RoomSortOrder;

		public Task Started { get; init; } = Task.CompletedTask;
	}

	private sealed class TestDialog : DialogViewModel<bool>
	{
		public TestDialog(bool isBusy = false)
		{
			IsBusy = isBusy;
		}

		public override string Title => "test";
	}

	private sealed class FakeShell(Events events) : IApplicationShell
	{
		public bool StartMinimized => false;

		public void ShowMainWindow()
		{
			events.Enqueue(nameof(ShowMainWindow));
		}

		public void BeginShutdown()
		{
			events.Enqueue(nameof(BeginShutdown));
		}

		public void Shutdown()
		{
			events.Enqueue(nameof(Shutdown));
		}
	}

	private sealed class FakeLifecycle(Events events, Task started) : IAppLifecycleService
	{
		public const string StartEvent = "Start";
		public const string StartedEvent = "Started";

		public Exception? Failure { get; init; }

		public async Task StartAsync(CancellationToken cancellationToken = default)
		{
			events.Enqueue(StartEvent);
			await started.WaitAsync(cancellationToken);
			events.Enqueue(StartedEvent);
		}

		public Task StopAsync()
		{
			events.Enqueue("Stop");
			return Failure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
		}
	}

	private sealed class FakeAutoStart(Events events) : IAutoStartService
	{
		public const string TakeOverEvent = "TakeOverAutoStart";
		public const string ReadEvent = "ReadAutoStart";

		public bool IsSupported => true;

		public bool IsEnabled()
		{
			events.Enqueue(ReadEvent);
			return false;
		}

		public void SetEnabled(bool enabled)
		{
			throw new NotSupportedException();
		}

		public void TakeOverExisting()
		{
			events.Enqueue(TakeOverEvent);
		}
	}

	private sealed class FakeAccountAppService(string? savedCookie) : IAccountAppService
	{
		public Task<string?> GetCookieAsync(CancellationToken cancellationToken = default)
		{
			return Task.FromResult(savedCookie);
		}

		public Task SetCookieAsync(string? cookie, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task<AccountStatus?> GetStatusAsync(CancellationToken cancellationToken = default)
		{
			return Task.FromResult<AccountStatus?>(null);
		}

		public Task<CookieRenewal> RenewCookieAsync(CancellationToken cancellationToken = default)
		{
			return Task.FromResult(CookieRenewal.Skipped);
		}

		public Task<QrCodeLoginTicketDto> CreateQrCodeLoginAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public IAsyncEnumerable<QrCodeLoginState> WatchQrCodeLoginAsync(string key, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task LogoutAsync(CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}
	}

	private sealed class IdleTasks(Events events) : IBackgroundTaskAppService
	{
		public const string ReadEvent = "GetTasks";

		public long Version => 0;

		public bool HasActiveTasks => false;

		public IReadOnlyList<BackgroundTaskSnapshot> GetTasks()
		{
			events.Enqueue(ReadEvent);
			return [];
		}

		public void Cancel(Guid id)
		{
		}

		public void CancelAll()
		{
		}

		public void RemoveFinished()
		{
		}
	}

	private sealed class FakeRoomAppService(Events events, bool isRecording) : RoomAppServiceStub
	{
		public const string ReadEvent = "GetRooms";

		public override bool IsRecording => isRecording;

		public override IReadOnlyList<RoomSnapshot> GetRooms()
		{
			events.Enqueue(ReadEvent);
			return [];
		}
	}

	private sealed class FakeLogStore(Events events) : ILogStore
	{
		public const string ReadEvent = "GetLogs";

		public long Version => 0;

		public IReadOnlyList<LogEntry> GetEntries()
		{
			events.Enqueue(ReadEvent);
			return [];
		}
	}

	private sealed class NoFFmpeg : MediaToolAppServiceStub
	{
		public override Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken = default)
		{
			return Task.FromResult<string?>(null);
		}
	}

	private sealed class NoUpdate : IUpdateAppService
	{
		public string CurrentVersion => "1.0.0";

		public Task<UpdateCheckResult> CheckForUpdateAsync(bool includePreRelease, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public Task<UpdateCheckResult?> TryCheckForUpdateAsync(bool includePreRelease, CancellationToken cancellationToken = default)
		{
			return Task.FromResult<UpdateCheckResult?>(null);
		}
	}

	private sealed class NoDiskSpace : IDiskSpaceService
	{
		public DiskSpaceInfo? GetDiskSpace(string path)
		{
			return null;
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
