using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using ReactiveUI.Primitives;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class FollowedRoomImportViewModelTest
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	private static readonly FollowedRoomDto[] Followed =
	[
		new(6154037, "Asaki大人", "GTA6", LiveStatus.Live, false),
		new(5440, "官方", string.Empty, LiveStatus.Idle, true),
		new(22907643, "Asahi", "chat", LiveStatus.Idle, false),
		new(7777, "其他", string.Empty, LiveStatus.Round, false)
	];

	[Test]
	public async Task SearchMatchesStreamerNameOrRoomIdAsync()
	{
		using FollowedRoomImportViewModel dialog = Open(new FakeRoomAppService(Followed));

		dialog.SearchText = " asa ";
		long[] byName = VisibleRoomIds(dialog);
		dialog.SearchText = "544";
		long[] byRoomId = VisibleRoomIds(dialog);
		dialog.SearchText = null;
		long[] all = VisibleRoomIds(dialog);

		using (Assert.Multiple())
		{
			await Assert.That(dialog.State).IsEqualTo(FollowedRoomLoadState.Loaded);
			await Assert.That(byName).IsEquivalentTo([6154037L, 22907643]);
			await Assert.That(byRoomId).IsEquivalentTo([5440L]);
			await Assert.That(all).Count().IsEqualTo(Followed.Length);
		}
	}

	[Test]
	public async Task SelectAllOnlySelectsVisibleRoomsThatAreNotAddedAsync()
	{
		using FollowedRoomImportViewModel dialog = Open(new FakeRoomAppService(Followed));

		dialog.SearchText = "a";
		dialog.AreAllVisibleSelected = true;
		bool? afterSelectAll = dialog.AreAllVisibleSelected;
		long[] selectedAfterSelectAll = [.. dialog.VisibleRooms.Where(static room => room.IsSelected).Select(static room => room.RoomId)];

		dialog.SearchText = "7777";
		bool? afterSearch = dialog.AreAllVisibleSelected;
		dialog.SearchText = null;
		bool? withAll = dialog.AreAllVisibleSelected;

		using (Assert.Multiple())
		{
			await Assert.That(selectedAfterSelectAll).IsEquivalentTo([6154037L, 22907643]);
			await Assert.That(afterSelectAll).IsTrue();
			await Assert.That(afterSearch).IsFalse();
			await Assert.That(withAll).IsNull();
			await Assert.That(dialog.SelectedCount).IsEqualTo(2);
			await Assert.That(dialog.ImportText).IsEqualTo(AppLanguage.Current.ImportCount.ToString("2"));
		}
	}

	[Test]
	public async Task AddedRoomsCannotBeSelectedAsync()
	{
		using FollowedRoomImportViewModel dialog = Open(new FakeRoomAppService(Followed));
		FollowedRoomItemViewModel added = dialog.VisibleRooms.Single(static room => room.IsAdded);

		added.IsSelected = true;
		dialog.SearchText = "5440";
		dialog.AreAllVisibleSelected = true;

		using (Assert.Multiple())
		{
			await Assert.That(added.IsSelected).IsFalse();
			await Assert.That(dialog.SelectedCount).IsEqualTo(0);
			await Assert.That(dialog.HasSelectableVisibleRooms).IsFalse();
			await Assert.That(dialog.AreAllVisibleSelected).IsFalse();
			await Assert.That(((ICommand)dialog.ImportCommand).CanExecute(null)).IsFalse();
		}
	}

	[Test]
	[Arguments(true, true, false)]
	[Arguments(false, false, true)]
	public async Task ImportAppliesTheTogglesToEveryRoomAndClosesAsync(bool isRecordingEnabled, bool isDanmakuEnabled, bool isNotificationEnabled, CancellationToken cancellationToken)
	{
		FakeRoomAppService rooms = new(Followed);
		RecordingNotifications notifications = new();
		using FollowedRoomImportViewModel dialog = Open(rooms, notifications);
		(bool Recording, bool Danmaku, bool Notification) defaults = (dialog.IsRecordingEnabled, dialog.IsDanmakuEnabled, dialog.IsNotificationEnabled);

		Select(dialog, 6154037, 22907643);
		dialog.IsRecordingEnabled = isRecordingEnabled;
		dialog.IsDanmakuEnabled = isDanmakuEnabled;
		dialog.IsNotificationEnabled = isNotificationEnabled;
		((ICommand)dialog.ImportCommand).Execute(null);
		bool result = await dialog.Result.WaitAsync(cancellationToken);
		RoomSettingsDto[] added = await Assert.That(rooms.Added).HasSingleItem();
		ShownNotification notification = await Assert.That(notifications.Shown).HasSingleItem();

		RoomSettingsDto template = new() { RoomId = 0, IsRecordingEnabled = isRecordingEnabled, IsDanmakuEnabled = isDanmakuEnabled, IsNotificationEnabled = isNotificationEnabled };

		using (Assert.Multiple())
		{
			await Assert.That(defaults).IsEqualTo((RoomDefaults.IsRecordingEnabled, DanmakuDefaults.IsEnabled, false));
			await Assert.That(result).IsTrue();
			await Assert.That(added).IsEquivalentTo([template with { RoomId = 6154037 }, template with { RoomId = 22907643 }], EqualityComparer<RoomSettingsDto>.Default, CollectionOrdering.Matching);
			await Assert.That(notification.Type).IsEqualTo(AppNotificationType.Success);
		}
	}

	[Test]
	public async Task PartialFailureKeepsTheDialogOpenWithTheFailedRoomsSelectedAsync(CancellationToken cancellationToken)
	{
		FakeRoomAppService rooms = new(Followed)
		{
			AddRange = static settings => [.. settings.Select(static item => item.RoomId is 7777 ? new RoomAddResult.Failed(item.RoomId, new RoomLookupFailure.Other("boom")) : (RoomAddResult)new RoomAddResult.Skipped(item.RoomId))]
		};
		using FollowedRoomImportViewModel dialog = Open(rooms);

		Select(dialog, 6154037, 7777);
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);

		FollowedRoomItemViewModel skipped = dialog.VisibleRooms.Single(static room => room.RoomId is 6154037);

		using (Assert.Multiple())
		{
			await Assert.That(dialog.Result.IsCompleted).IsFalse();
			await Assert.That(dialog.ErrorMessage).Contains(AppLanguage.Current.NamedReason.ToString("其他", "boom"));
			await Assert.That(skipped.IsAdded).IsTrue();
			await Assert.That(SelectedRoomIds(dialog)).IsEquivalentTo([7777L]);
		}
	}

	// 退出时房间已经停止，导入也就不做了；程序马上就关，不留提示，运行时自带的取消消息也没有本地化
	[Test]
	public async Task ImportingAfterTheRoomsStoppedShowsNoErrorAsync(CancellationToken cancellationToken)
	{
		using FollowedRoomImportViewModel dialog = Open(new FakeRoomAppService(Followed) { AddRange = static _ => throw new OperationCanceledException() });

		Select(dialog, 7777);
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(dialog.ErrorMessage).IsNull();
			await Assert.That(dialog.Result.IsCompleted).IsFalse();
		}
	}

	// 每种原因用的资源键和参数；房间号按 AppLanguage.FormatCulture 格式化
	public static IEnumerable<TestDataRow<Func<(RoomLookupFailure Failure, string Expected)>>> FailureCases()
	{
		yield return new(static () => (new RoomLookupFailure.InvalidRoomId(), AppLanguage.Current.InvalidRoomId), DisplayName: "invalid room id");
		yield return new(static () => (new RoomLookupFailure.RoomNotFound(7777), AppLanguage.Current.RoomNotFound.ToString(7777.ToString(AppLanguage.FormatCulture))), DisplayName: "room not found");
		yield return new(static () => (new RoomLookupFailure.RateLimited(), AppLanguage.Current.RequestRateLimited), DisplayName: "rate limited");
		yield return new(static () => (new RoomLookupFailure.RequestTimedOut(), AppLanguage.Current.RequestTimedOut), DisplayName: "request timed out");
		yield return new(static () => (new RoomLookupFailure.Other("boom"), "boom"), DisplayName: "exception message");
	}

	[Test]
	[MethodDataSource(nameof(FailureCases))]
	public async Task FailedRoomIsListedWithTheResourceTextOfItsReasonAsync(RoomLookupFailure failure, string expected, CancellationToken cancellationToken)
	{
		using FollowedRoomImportViewModel dialog = Open(FailingWith(failure));

		Select(dialog, 7777);
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);

		await Assert.That(dialog.ErrorMessage).IsEqualTo(ImportFailed(expected));
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task FailedRoomsFollowALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		using FollowedRoomImportViewModel dialog = Open(FailingWith(new RoomLookupFailure.RequestTimedOut()));
		Select(dialog, 7777);
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);
		string? before = dialog.ErrorMessage;
		string expectedBefore = ImportFailed(AppLanguage.Current.RequestTimedOut);

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(dialog.ErrorMessage).IsEqualTo(ImportFailed(AppLanguage.Current.RequestTimedOut)).And.IsNotEqualTo(expectedBefore);
		}
	}

	private static FakeRoomAppService FailingWith(RoomLookupFailure failure)
	{
		return new FakeRoomAppService(Followed) { AddRange = settings => [.. settings.Select(item => (RoomAddResult)new RoomAddResult.Failed(item.RoomId, failure))] };
	}

	private static string ImportFailed(string reason)
	{
		return string.Join(Environment.NewLine, AppLanguage.Current.RoomsImportFailed.ToString("1"), AppLanguage.Current.NamedReason.ToString("其他", reason));
	}

	[Test]
	public async Task NotLoggedInAsksToLogInAsync()
	{
		int loginRequests = 0;
		using FollowedRoomImportViewModel dialog = Open(new FakeRoomAppService(Followed) { Failure = new LoginRequiredException() }, showLogin: () => ++loginRequests);

		FollowedRoomLoadState state = dialog.State;
		((ICommand)dialog.LoginCommand).Execute(null);

		using (Assert.Multiple())
		{
			await Assert.That(state).IsEqualTo(FollowedRoomLoadState.LoginRequired);
			await Assert.That(loginRequests).IsEqualTo(1);
			await Assert.That(dialog.Result.IsCompleted).IsTrue();
		}
	}

	[Test]
	public async Task FailedLoadingShowsTheErrorAndCanBeRetriedAsync()
	{
		FakeRoomAppService rooms = new(Followed) { Failure = new InvalidOperationException("加载失败") };
		using FollowedRoomImportViewModel dialog = Open(rooms);

		(FollowedRoomLoadState state, string? error) = (dialog.State, dialog.LoadError);
		rooms.Failure = null;
		((ICommand)dialog.ReloadCommand).Execute(null);

		using (Assert.Multiple())
		{
			await Assert.That(state).IsEqualTo(FollowedRoomLoadState.Failed);
			await Assert.That(error).IsEqualTo("加载失败");
			await Assert.That(dialog.State).IsEqualTo(FollowedRoomLoadState.Loaded);
			await Assert.That(dialog.VisibleRooms).Count().IsEqualTo(Followed.Length);
		}
	}

	// 其他异常只有消息原文，切换语言后不变
	[Test]
	[NotInParallel]
	public async Task UnexpectedFailuresKeepTheirMessagesAfterALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		FakeRoomAppService rooms = new(Followed) { Failure = new InvalidOperationException("加载失败"), AddRange = static _ => throw new IOException("磁盘已满") };
		using FollowedRoomImportViewModel failedLoading = Open(rooms);
		rooms.Failure = null;
		using FollowedRoomImportViewModel failedImport = Open(rooms);
		Select(failedImport, 7777);
		await failedImport.ImportCommand.Execute().ToTask(cancellationToken);

		AppLanguage.SetCurrent(Chinese, Chinese);

		await Assert.That((failedLoading.LoadError, failedImport.ErrorMessage)).IsEqualTo(("加载失败", "磁盘已满"));
	}

	[Test]
	[NotInParallel]
	public async Task ClearedErrorsStayClearedAfterALanguageSwitchAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		int imports = 0;
		FakeRoomAppService rooms = new(Followed)
		{
			Failure = new UserFriendlyException(new RoomLookupFailure.RateLimited()),
			AddRange = settings => ++imports is 1 ? throw new UserFriendlyException(new RoomLookupFailure.RateLimited()) : [.. settings.Select(static item => new RoomAddResult.Added(item.RoomId))]
		};
		using FollowedRoomImportViewModel dialog = Open(rooms);
		string? loadError = dialog.LoadError;
		rooms.Failure = null;
		((ICommand)dialog.ReloadCommand).Execute(null);
		Select(dialog, 7777);
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);
		string? importError = dialog.ErrorMessage;
		await dialog.ImportCommand.Execute().ToTask(cancellationToken);
		string shown = AppLanguage.Current.RequestRateLimited;

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That((loadError, importError)).IsEqualTo((shown, shown));
			await Assert.That((dialog.LoadError, dialog.ErrorMessage)).IsEqualTo((null, null));
		}
	}

	private static FollowedRoomImportViewModel Open(FakeRoomAppService rooms, RecordingNotifications? notifications = null, Action? showLogin = null)
	{
		FollowedRoomImportViewModel dialog = new(rooms, notifications ?? new RecordingNotifications(), showLogin ?? (static () => { }));
		dialog.OnOpened();
		return dialog;
	}

	private static void Select(FollowedRoomImportViewModel dialog, params long[] roomIds)
	{
		foreach (FollowedRoomItemViewModel room in dialog.VisibleRooms.Where(room => roomIds.Contains(room.RoomId)))
		{
			room.IsSelected = true;
		}
	}

	private static long[] VisibleRoomIds(FollowedRoomImportViewModel dialog)
	{
		return [.. dialog.VisibleRooms.Select(static room => room.RoomId)];
	}

	private static long[] SelectedRoomIds(FollowedRoomImportViewModel dialog)
	{
		dialog.SearchText = null;
		return [.. dialog.VisibleRooms.Where(static room => room.IsSelected).Select(static room => room.RoomId)];
	}

	private sealed class FakeRoomAppService(IReadOnlyList<FollowedRoomDto> followed) : RoomAppServiceStub
	{
		public Exception? Failure { get; set; }

		public Func<IReadOnlyList<RoomSettingsDto>, IReadOnlyList<RoomAddResult>> AddRange { get; init; } = static settings => [.. settings.Select(static item => new RoomAddResult.Added(item.RoomId))];

		public ConcurrentQueue<RoomSettingsDto[]> Added { get; } = new();

		public override Task<IReadOnlyList<RoomAddResult>> AddRangeAsync(IReadOnlyList<RoomSettingsDto> settings, CancellationToken cancellationToken = default)
		{
			Added.Enqueue([.. settings]);
			return Task.FromResult(AddRange(settings));
		}

		public override async IAsyncEnumerable<FollowedRoomDto> GetFollowedRoomsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
		{
			if (Failure is { } failure)
			{
				throw failure;
			}

			foreach (FollowedRoomDto room in followed)
			{
				yield return room;
			}

			await Task.CompletedTask;
		}
	}
}
