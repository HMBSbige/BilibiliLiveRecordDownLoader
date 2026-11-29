using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Infrastructure.Http;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Primitives;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Web;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RoomAppServiceTest
{
	private const long ExistingRoomId = 22907643;

	private const long FirstRoomId = 6154037;
	private const long SecondRoomId = 5440;
	private const long ThirdRoomId = 21452505;
	private const long FourthRoomId = 7777;
	private const long FifthRoomId = 8888;

	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	private static readonly (long RoomId, long ShortId, string UserName)[] KnownRooms = [(FirstRoomId, 732, "Asaki大人"), (SecondRoomId, 1, "官方"), (ExistingRoomId, 0, "已有"), (ThirdRoomId, 0, "第三"), (FourthRoomId, 0, "第四"), (FifthRoomId, 0, "第五")];

	[Test]
	public async Task AddRangeResolvesShortIdsInOneLookupAndWritesConfigOnceAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(732), Room(ExistingRoomId), Room(6154037), Room(1)], cancellationToken);
		RoomSnapshot resolved = harness.Rooms.GetRooms().Single(static room => room.RoomId is 6154037);

		using (Assert.Multiple())
		{
			await Assert.That(results).IsEquivalentTo((RoomAddResult[])[new RoomAddResult.Added(732), new RoomAddResult.Skipped(ExistingRoomId), new RoomAddResult.Skipped(6154037), new RoomAddResult.Added(1)], CollectionOrdering.Matching);
			await Assert.That((resolved.ShortId, resolved.UserName)).IsEqualTo((732L, "Asaki大人"));
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(1);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo([ExistingRoomId, 6154037, 5440], CollectionOrdering.Matching);
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.RoomId)).IsEquivalentTo([ExistingRoomId, 6154037, 5440], CollectionOrdering.Matching);
			await Assert.That(harness.RoomInfoQueries).Contains("732,6154037,1");
			await Assert.That(harness.RoomInfoQueries).DoesNotContain("732");
			await Assert.That(harness.RoomInfoQueries).DoesNotContain("1");
		}
	}

	[Test]
	public async Task AddRangeReportsFailuresWithoutDroppingTheOtherRoomsAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(404404), Room(0), Room(5440)], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(results[0]).IsEqualTo(new RoomAddResult.Failed(404404, new RoomLookupFailure.RoomNotFound(404404)));
			await Assert.That(results[1]).IsEqualTo(new RoomAddResult.Failed(0, new RoomLookupFailure.InvalidRoomId()));
			await Assert.That(results[2]).IsTypeOf<RoomAddResult.Added>().And.Member(static added => added.RequestedRoomId, static id => id.IsEqualTo(5440));
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(1);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo([ExistingRoomId, 5440], CollectionOrdering.Matching);
			await Assert.That(harness.RoomInfoQueries).Contains("404404");
		}
	}

	[Test]
	public async Task AddRangeFallsBackToSingleLookupsWhenTheBatchIsRejectedAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync(rejectBatch: true);

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(732), Room(1)], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(results).All(static result => result is RoomAddResult.Added);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo([ExistingRoomId, 6154037, 5440], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task AddRangeFailsTheChunkWithoutRetryingWhenTheRequestFailsAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.RoomInfoStatus = HttpStatusCode.PreconditionFailed;

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(732), Room(1)], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(results).IsEquivalentTo([new RoomAddResult.Failed(732, new RoomLookupFailure.RateLimited()), new RoomAddResult.Failed(1, new RoomLookupFailure.RateLimited())], EqualityComparer<RoomAddResult>.Default, CollectionOrdering.Matching);
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
			await Assert.That(harness.Rooms.GetRooms()).HasSingleItem();
			await Assert.That(harness.RoomInfoQueries).IsEquivalentTo(["732,1"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task FollowedRoomsAreMarkedAddedByRoomIdOrShortIdAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		await harness.Rooms.AddRangeAsync([Room(6154037)], cancellationToken);
		harness.Handler.Following = """{"code":0,"data":{"totalPage":1,"list":[{"roomid":732,"uname":"Asaki大人","live_status":1},{"roomid":22907643,"uname":"已有"},{"roomid":5440,"uname":"官方","title":"t"}]}}""";

		List<FollowedRoomDto> rooms = await harness.Rooms.GetFollowedRoomsAsync(cancellationToken).ToListAsync(cancellationToken);

		FollowedRoomDto[] expected =
		[
			new(732, "Asaki大人", string.Empty, LiveStatus.Live, true),
			new(ExistingRoomId, "已有", string.Empty, LiveStatus.Idle, true),
			new(5440, "官方", "t", LiveStatus.Idle, false)
		];

		await Assert.That(rooms).IsEquivalentTo(expected, CollectionOrdering.Matching);
	}

	[Test]
	public async Task FollowedRoomsRequireLoginAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.Following = """{"code":-101,"message":"账号未登录","ttl":1}""";

		LoginRequiredException? exception = await Assert.ThrowsAsync<LoginRequiredException>(async () => await harness.Rooms.GetFollowedRoomsAsync(cancellationToken).ToListAsync(cancellationToken));

		await Assert.That(exception?.Failure).IsEqualTo(new AccountFailure.LoginRequired());
	}

	[Test]
	public async Task BlockedFollowedRoomsFailWithAReadableMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.FollowingStatus = HttpStatusCode.PreconditionFailed;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(async () => await harness.Rooms.GetFollowedRoomsAsync(cancellationToken).ToListAsync(cancellationToken)).WithMessage(AppLanguage.Current.RequestRateLimited);

		await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.RateLimited());
	}

	[Test]
	public async Task TimedOutFollowedRoomsFailWithALocalizedMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TimesOut = true;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(async () => await harness.Rooms.GetFollowedRoomsAsync(cancellationToken).ToListAsync(cancellationToken)).WithMessage(AppLanguage.Current.RequestTimedOut);

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.RequestTimedOut());
			await Assert.That(exception?.InnerException).IsTypeOf<TimeoutException>().And.Member(static timeout => timeout.Message, static message => message.IsEqualTo(AppLanguage.Current.RequestTimedOut));
		}
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task TimedOutFollowedRoomsFollowALanguageSwitchInTheImportDialogAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TimesOut = true;
		using FollowedRoomImportViewModel dialog = new(harness.Rooms, new RecordingNotifications(), static () => { });
		dialog.OnOpened();
		await TestWait.UntilAsync(() => dialog.State is FollowedRoomLoadState.Failed, "loading the followed rooms fails", cancellationToken);
		string? before = dialog.LoadError;
		string expectedBefore = AppLanguage.Current.RequestTimedOut;

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(dialog.LoadError).IsEqualTo(AppLanguage.Current.RequestTimedOut).And.IsNotEqualTo(expectedBefore);
		}
	}

	[Test]
	public async Task AddingAnUnknownRoomFailsWithALocalizedMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.AddAsync(Room(404404), cancellationToken)).WithMessage(AppLanguage.Current.RoomNotFound.ToString(404404));

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.RoomNotFound(404404));
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AddingAnExistingRoomByItsShortIdFailsWithoutWritingConfigAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		int updates = harness.Config.UpdateCount;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.AddAsync(Room(732), cancellationToken)).WithMessage(AppLanguage.Current.RoomAlreadyExists.ToString(FirstRoomId));

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RoomFailure.AlreadyExists(FirstRoomId));
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(updates);
		}
	}

	[Test]
	public async Task AddingARoomWhileBlockedFailsWithAReadableMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.RoomInfoStatus = HttpStatusCode.PreconditionFailed;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.AddAsync(Room(732), cancellationToken)).WithMessage(AppLanguage.Current.RequestRateLimited);

		await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.RateLimited());
	}

	[Test]
	public async Task AddingARoomThatTimesOutFailsWithALocalizedMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TimesOut = true;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.AddAsync(Room(732), cancellationToken)).WithMessage(AppLanguage.Current.RequestTimedOut);

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.RequestTimedOut());
			await Assert.That(exception?.InnerException).IsTypeOf<TimeoutException>().And.Member(static timeout => timeout.Message, static message => message.IsEqualTo(AppLanguage.Current.RequestTimedOut));
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
		}
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task TimedOutAddFollowsALanguageSwitchInTheEditorAsync(CancellationToken cancellationToken)
	{
		using AppLanguageScope language = new(English, English);
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TimesOut = true;
		using RoomEditorViewModel editor = new(null, AppConfig.CreateDefault().ToSettingsDto(), harness.Rooms.AddAsync);
		editor.RoomIdText = "732";
		await editor.SaveCommand.Execute().ToTask(cancellationToken);
		string? before = editor.ErrorMessage;
		string expectedBefore = AppLanguage.Current.RequestTimedOut;

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(editor.ErrorMessage).IsEqualTo(AppLanguage.Current.RequestTimedOut).And.IsNotEqualTo(expectedBefore);
		}
	}

	[Test]
	public async Task AddRangeReportsARequestTimeoutAsItsOwnReasonAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TimesOut = true;

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(732), Room(1)], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(results).IsEquivalentTo([new RoomAddResult.Failed(732, new RoomLookupFailure.RequestTimedOut()), new RoomAddResult.Failed(1, new RoomLookupFailure.RequestTimedOut())], EqualityComparer<RoomAddResult>.Default, CollectionOrdering.Matching);
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AddRangeFailsTheChunkWithoutRetryingWhenThePlatformIsUnreachableAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.RoomInfoFailure = new HttpRequestException("offline");

		IReadOnlyList<RoomAddResult> results = await harness.Rooms.AddRangeAsync([Room(732), Room(1)], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(results).IsEquivalentTo([new RoomAddResult.Failed(732, new RoomLookupFailure.Other("offline")), new RoomAddResult.Failed(1, new RoomLookupFailure.Other("offline"))], EqualityComparer<RoomAddResult>.Default, CollectionOrdering.Matching);
			await Assert.That(harness.RoomInfoQueries).IsEquivalentTo(["732,1"], CollectionOrdering.Matching);
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task RefreshAppliesOneBatchedAnswerToEachRoomAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.TitlesBatchAnswers = true;
		await harness.Rooms.AddRangeAsync([Room(FirstRoomId), Room(SecondRoomId)], cancellationToken);

		// 等各房间启动时自己的状态查询都用上，免得晚到的应答覆盖刷新的结果
		await TestWait.UntilAsync(() => harness.Rooms.GetRooms().All(static room => room.Title is ""), "every room applied its own status check", cancellationToken);
		await harness.Rooms.RefreshAsync([ExistingRoomId, FirstRoomId], cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(harness.RoomInfoQueries).Contains("22907643,6154037");
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.Title)).IsEquivalentTo((string?[])["22907643", "6154037", ""], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task BlockedRefreshFailsWithAReadableMessageAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		harness.Handler.RoomInfoStatus = HttpStatusCode.PreconditionFailed;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.RefreshAsync([ExistingRoomId], cancellationToken)).WithMessage(AppLanguage.Current.RequestRateLimited);

		await Assert.That(exception?.Failure).IsTypeOf<RoomFailure.RefreshFailed>().And.Member(static failed => failed.Failures, static failures => failures.IsEquivalentTo([new RoomLookupFailure.RateLimited()], EqualityComparer<RoomLookupFailure>.Default, CollectionOrdering.Matching));
	}

	// 被拦截时每个房间的原因相同，只显示一次
	[Test]
	public async Task RefreshShowsTheSameReasonOfSeveralRoomsOnceAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		harness.Handler.RoomInfoStatus = HttpStatusCode.PreconditionFailed;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.RefreshAsync([ExistingRoomId, FirstRoomId], cancellationToken)).WithMessage(AppLanguage.Current.RequestRateLimited);

		await Assert.That(exception?.Failure).IsTypeOf<RoomFailure.RefreshFailed>().And.Member(static failed => failed.Failures, static failures => failures.IsEquivalentTo([new RoomLookupFailure.RateLimited(), new RoomLookupFailure.RateLimited()], EqualityComparer<RoomLookupFailure>.Default, CollectionOrdering.Matching));
	}

	[Test]
	public async Task RefreshFailureListsEachDistinctReasonOnALineAsync()
	{
		RoomFailure.RefreshFailed failure = new([new RoomLookupFailure.RoomNotFound(404404), new RoomLookupFailure.RateLimited(), new RoomLookupFailure.RoomNotFound(404404)]);

		await Assert.That(failure.DisplayText).IsEqualTo(string.Join(Environment.NewLine, AppLanguage.Current.RoomNotFound.ToString(404404.ToString(AppLanguage.FormatCulture)), AppLanguage.Current.RequestRateLimited));
	}

	[Test]
	public async Task UpdatingAnUnknownRoomFailsWithoutWritingConfigAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		int updates = harness.Config.UpdateCount;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => harness.Rooms.UpdateAsync(Room(404404), cancellationToken)).WithMessage(AppLanguage.Current.InvalidRoomId);

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new RoomLookupFailure.InvalidRoomId());
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(updates);
		}
	}

	[Test]
	public async Task StopWaitsForRemovedRoomsThatAreStillClosingAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
		harness.Handler.RoomInfoGate = released.Task;

		await harness.Rooms.UpdateAsync(Room(ExistingRoomId) with { StatusCheckInterval = TimeSpan.FromMinutes(1) }, cancellationToken);
		await TestWait.UntilAsync(() => harness.Handler.RoomInfoQueries.Contains(ExistingRoomId.ToString(CultureInfo.InvariantCulture)), "the status check is in flight", cancellationToken);

		Task removing = harness.Rooms.RemoveAsync([ExistingRoomId], cancellationToken);
		Task stopping = harness.Rooms.StopAsync();
		(bool stoppedEarly, bool isRecording) = (stopping.IsCompleted, harness.Rooms.IsRecording);

		released.SetResult();
		await Task.WhenAll(removing, stopping);

		using (Assert.Multiple())
		{
			await Assert.That(stoppedEarly).IsFalse();
			await Assert.That(isRecording).IsTrue();
			await Assert.That(harness.Rooms.IsRecording).IsFalse();
		}
	}

	// 查询房间信息时退出：停止之后建的会话没有人再释放
	[Test]
	[MethodDataSource(nameof(AddsDuringStop))]
	public async Task AddingWhileStoppingCreatesNoSessionAsync(Func<IRoomAppService, CancellationToken, Task> add, CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
		harness.Handler.RoomInfoGate = released.Task;

		Task adding = add(harness.Rooms, cancellationToken);
		await TestWait.UntilAsync(() => harness.RoomInfoQueries.Any(static query => query.Contains(FirstRoomId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)), "the room is being looked up", cancellationToken);
		await harness.Rooms.StopAsync();
		released.SetResult();

		using (Assert.Multiple())
		{
			await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => adding);
			await Assert.That(harness.Rooms.GetRooms()).IsEmpty();
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(0);
		}
	}

	public static IEnumerable<TestDataRow<Func<Func<IRoomAppService, CancellationToken, Task>>>> AddsDuringStop()
	{
		yield return new(static () => static (rooms, cancellationToken) => rooms.AddAsync(Room(FirstRoomId), cancellationToken), DisplayName: "Add");
		yield return new(static () => static (rooms, cancellationToken) => rooms.AddRangeAsync([Room(FirstRoomId), Room(SecondRoomId)], cancellationToken), DisplayName: "AddRange");
	}

	// 启动途中就退出时，停止先于启动完成
	[Test]
	public async Task StartingAfterStopCreatesNoSessionAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync(isStarted: false);

		await harness.Rooms.StopAsync();
		await harness.Rooms.StartAsync(cancellationToken);

		await Assert.That(harness.Rooms.GetRooms()).IsEmpty();
	}

	[Test]
	[MethodDataSource(nameof(RoomListChanges))]
	public async Task RoomChangesReplaceTheRoomListInsteadOfChangingItAsync(Func<IRoomAppService, CancellationToken, Task> change, RoomSettingsDto[] expected, CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		IReadOnlyList<RoomConfig> listed = harness.AppConfig.Rooms;
		RoomConfig[] original = [.. listed];

		await change(harness.Rooms, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(listed).IsEquivalentTo(original, ReferenceEqualityComparer.Instance, CollectionOrdering.Matching);
			await Assert.That(harness.AppConfig.Rooms.Select(static room => room.ToDto())).IsEquivalentTo(expected, CollectionOrdering.Matching);
		}
	}

	public static IEnumerable<TestDataRow<Func<(Func<IRoomAppService, CancellationToken, Task> Change, RoomSettingsDto[] Expected)>>> RoomListChanges()
	{
		yield return new(static () => (static (rooms, cancellationToken) => rooms.AddAsync(Room(FifthRoomId), cancellationToken), Rooms(ExistingRoomId, FirstRoomId, SecondRoomId, ThirdRoomId, FourthRoomId, FifthRoomId)), DisplayName: "Add");
		yield return new(static () => (static (rooms, cancellationToken) => rooms.UpdateAsync(Room(FirstRoomId) with { IsRecordingEnabled = false }, cancellationToken), [Room(ExistingRoomId), Room(FirstRoomId) with { IsRecordingEnabled = false }, Room(SecondRoomId), Room(ThirdRoomId), Room(FourthRoomId)]), DisplayName: "Update");
		yield return new(static () => (static (rooms, cancellationToken) => rooms.MoveAsync([FourthRoomId], ExistingRoomId, cancellationToken), Rooms(FourthRoomId, ExistingRoomId, FirstRoomId, SecondRoomId, ThirdRoomId)), DisplayName: "Move");
		yield return new(static () => (static (rooms, cancellationToken) => rooms.RemoveAsync([FirstRoomId], cancellationToken), Rooms(ExistingRoomId, SecondRoomId, ThirdRoomId, FourthRoomId)), DisplayName: "Remove");

		static RoomSettingsDto[] Rooms(params long[] roomIds)
		{
			return [.. roomIds.Select(Room)];
		}
	}

	[Test]
	[MethodDataSource(nameof(MoveCases))]
	public async Task MoveKeepsTheRelativeOrderAndWritesConfigOnceAsync(long[] roomIds, long? before, long[] expected, CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		(int updates, long version) = (harness.Config.UpdateCount, harness.Rooms.Version);

		await harness.Rooms.MoveAsync(roomIds, before, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.RoomId)).IsEquivalentTo(expected, CollectionOrdering.Matching);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo(expected, CollectionOrdering.Matching);
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(updates + 1);
			await Assert.That(harness.Rooms.Version).IsGreaterThan(version);
		}
	}

	public static IEnumerable<Func<(long[] RoomIds, long? Before, long[] Expected)>> MoveCases()
	{
		yield return static () => ([ThirdRoomId, FirstRoomId], ExistingRoomId, [FirstRoomId, ThirdRoomId, ExistingRoomId, SecondRoomId, FourthRoomId]);
		yield return static () => ([ExistingRoomId, SecondRoomId], null, [FirstRoomId, ThirdRoomId, FourthRoomId, ExistingRoomId, SecondRoomId]);
		yield return static () => ([FirstRoomId, ThirdRoomId], FirstRoomId, [ExistingRoomId, FirstRoomId, ThirdRoomId, SecondRoomId, FourthRoomId]);
	}

	[Test]
	[MethodDataSource(nameof(UnchangedMoveCases))]
	public async Task MoveThatChangesNothingDoesNotWriteConfigAsync(long[] roomIds, long? before, CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		long[] original = harness.ConfiguredRoomIds;
		int updates = harness.Config.UpdateCount;

		await harness.Rooms.MoveAsync(roomIds, before, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.RoomId)).IsEquivalentTo(original, CollectionOrdering.Matching);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo(original, CollectionOrdering.Matching);
			await Assert.That(harness.Config.UpdateCount).IsEqualTo(updates);
		}
	}

	public static IEnumerable<Func<(long[] RoomIds, long? Before)>> UnchangedMoveCases()
	{
		yield return static () => ([ExistingRoomId, FirstRoomId], SecondRoomId);
		yield return static () => ([ThirdRoomId, FourthRoomId], ThirdRoomId);
		yield return static () => ([404404], ExistingRoomId);
		yield return static () => ([FirstRoomId], 404404);
	}

	// 两个操作写配置的先后可以和改房间列表的先后相反
	[Test]
	public async Task ConfigFollowsTheRoomOrderWhenAnAddAndAMoveRaceAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateWithRoomsAsync(cancellationToken);
		TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
		harness.Config.HoldNextUpdate(async () =>
		{
			held.SetResult();
			await released.Task;
		});

		Task adding = Task.Run(() => harness.Rooms.AddAsync(Room(FifthRoomId), cancellationToken), cancellationToken);
		// 新房间已经在列表里，它的配置还没写，移动先写完
		await held.Task.WaitAsync(cancellationToken);
		await Task.Run(() => harness.Rooms.MoveAsync([ExistingRoomId], null, cancellationToken), cancellationToken);
		released.SetResult();
		await adding;

		long[] expected = [FirstRoomId, SecondRoomId, ThirdRoomId, FourthRoomId, FifthRoomId, ExistingRoomId];

		using (Assert.Multiple())
		{
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.RoomId)).IsEquivalentTo(expected, CollectionOrdering.Matching);
			await Assert.That(harness.ConfiguredRoomIds).IsEquivalentTo(expected, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task RoomAddedBeforeStartKeepsTheConfiguredRoomsAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync(isStarted: false);

		await harness.Rooms.AddAsync(Room(FirstRoomId), cancellationToken);
		long[] configured = harness.ConfiguredRoomIds;
		await harness.Rooms.StartAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(configured).IsEquivalentTo([ExistingRoomId, FirstRoomId], CollectionOrdering.Matching);
			await Assert.That(harness.Rooms.GetRooms().Select(static room => room.RoomId)).IsEquivalentTo([ExistingRoomId, FirstRoomId], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task RoomDirectoryIsWhereItsRecordingsAreWrittenAsync(CancellationToken cancellationToken)
	{
		await using Harness harness = await Harness.CreateAsync();
		string stem = RecordingFileLayout.GetRecordingStem(harness.AppConfig.RecordDirectory, FirstRoomId, DateTimeOffset.UnixEpoch, "标题");

		string directory = await harness.Rooms.GetDirectoryAsync(FirstRoomId, cancellationToken);

		await Assert.That(directory).IsEqualTo(Path.GetDirectoryName(stem));
	}

	private static RoomSettingsDto Room(long roomId)
	{
		return new RoomSettingsDto { RoomId = roomId };
	}

	private sealed class Harness : IAsyncDisposable
	{
		private readonly ServiceProvider _services;

		private Harness(ServiceProvider services, FakeConfigManager configManager, FakeBilibiliHandler handler)
		{
			_services = services;
			Config = configManager;
			Handler = handler;
			Rooms = services.GetRequiredService<RoomAppService>();
		}

		public AppConfig AppConfig => Config.LoadedConfig;

		public FakeConfigManager Config { get; }

		public FakeBilibiliHandler Handler { get; }

		public RoomAppService Rooms { get; }

		public long[] ConfiguredRoomIds => [.. AppConfig.Rooms.Select(static room => room.RoomId)];

		public string[] RoomInfoQueries => [.. Handler.RoomInfoQueries];

		public static async Task<Harness> CreateWithRoomsAsync(CancellationToken cancellationToken)
		{
			Harness harness = await CreateAsync();
			await harness.Rooms.AddRangeAsync([Room(FirstRoomId), Room(SecondRoomId), Room(ThirdRoomId), Room(FourthRoomId)], cancellationToken);
			return harness;
		}

		public static async Task<Harness> CreateAsync(bool rejectBatch = false, bool isStarted = true)
		{
			AppConfig config = AppConfig.CreateDefault() with { Rooms = [new RoomConfig { RoomId = ExistingRoomId }] };
			FakeConfigManager configManager = new(config);
			FakeBilibiliHandler handler = new() { RejectBatch = rejectBatch };

			ServiceProvider services = new ServiceCollection()
				.AddLogging()
				.AddSingleton<TimeProvider>(new FakeTimeProvider())
				.AddFakeConfig(configManager)
				.AddSingleton<INotificationService, RecordingNotifications>()
				.AddInfrastructure()
				.AddApplication()
				.AddHttpClient(HttpClientNames.BilibiliApi)
				.ConfigurePrimaryHttpMessageHandler(() => handler)
				.Services
				.BuildServiceProvider();

			Harness harness = new(services, configManager, handler);

			if (isStarted)
			{
				await harness.Rooms.StartAsync();
				await harness.WaitForStartupRefreshAsync();
			}

			return harness;
		}

		private async Task WaitForStartupRefreshAsync()
		{
			await TestWait.UntilAsync(() => Handler.RoomInfoQueries.Contains(ExistingRoomId.ToString(CultureInfo.InvariantCulture)), "the existing room is refreshed at startup", CancellationToken.None);

			Handler.RoomInfoQueries.Clear();
		}

		public async ValueTask DisposeAsync()
		{
			await Rooms.StopAsync();
			await _services.DisposeAsync();
		}
	}

	private sealed class FakeBilibiliHandler : HttpMessageHandler
	{
		public ConcurrentQueue<string> RoomInfoQueries { get; } = new();

		public bool RejectBatch { get; init; }

		public bool TitlesBatchAnswers { get; set; }

		public HttpStatusCode RoomInfoStatus { get; set; } = HttpStatusCode.OK;

		// 请求没有送达，在 HTTP 这一层抛出
		public Exception? RoomInfoFailure { get; set; }

		public string Following { get; set; } = """{"code":0,"data":{"totalPage":0,"list":[]}}""";

		public HttpStatusCode FollowingStatus { get; set; } = HttpStatusCode.OK;

		public bool TimesOut { get; set; }

		public Task? RoomInfoGate { get; set; }

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			if (TimesOut)
			{
				throw new TaskCanceledException(null, new TimeoutException());
			}

			Uri uri = request.RequestUri ?? throw new InvalidOperationException("The request has no uri.");

			switch (uri.AbsolutePath)
			{
				case "/xlive/web-room/v1/index/getRoomBaseInfo":
				{
					// 取门要在记下查询之前：测试看到启动时的刷新已记下就设门，那次刷新若在这之后才取门就会一直等下去，退出时释放会话也跟着卡住
					Task? roomInfoGate = RoomInfoGate;
					HttpResponseMessage response = RespondRoomInfo(HttpUtility.ParseQueryString(uri.Query).GetValues("room_ids") ?? []);

					if (roomInfoGate is { } gate)
					{
						await gate;
					}

					return response;
				}
				case "/xlive/web-ucenter/user/following":
				{
					return FollowingStatus is HttpStatusCode.OK ? Json(Following) : new HttpResponseMessage(FollowingStatus);
				}
				default:
				{
					return new HttpResponseMessage(HttpStatusCode.NotFound);
				}
			}
		}

		private HttpResponseMessage RespondRoomInfo(string[] roomIds)
		{
			RoomInfoQueries.Enqueue(string.Join(',', roomIds));

			if (RoomInfoFailure is { } failure)
			{
				throw failure;
			}

			if (RoomInfoStatus is not HttpStatusCode.OK)
			{
				return new HttpResponseMessage(RoomInfoStatus);
			}

			if (RejectBatch && roomIds.Length > 1)
			{
				return Json("""{"code":-400,"message":"请求错误","data":[]}""");
			}

			long[] requested = [.. roomIds.Select(static id => long.Parse(id, CultureInfo.InvariantCulture))];
			bool titled = TitlesBatchAnswers && roomIds.Length > 1;
			IEnumerable<string> rooms = KnownRooms
				.Where(room => Array.Exists(requested, id => id == room.RoomId || id == room.ShortId))
				.Select
				(
					room => $$"""
						"{{room.RoomId}}":{"room_id":{{room.RoomId}},"short_id":{{room.ShortId}},"uid":1,"uname":"{{room.UserName}}","title":"{{(titled ? room.RoomId : null)}}","live_status":0}
						"""
				);

			return Json("""{"code":0,"message":"OK","data":{"by_uids":{},"by_room_ids":{""" + string.Join(',', rooms) + "}}}");
		}

		private static HttpResponseMessage Json(string json)
		{
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
		}
	}
}
