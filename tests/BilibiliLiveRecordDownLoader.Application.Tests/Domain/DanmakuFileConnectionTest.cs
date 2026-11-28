namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class DanmakuFileConnectionTest
{
	private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
	private static readonly TimeSpan HalfSecond = TimeSpan.FromSeconds(0.5);
	private static readonly DanmakuMessage.Connected Anonymous = new(0);
	private static readonly DanmakuMessage.Connected LoggedIn = new(42);

	private readonly FakeTimeProvider _time = new();

	[Test]
	public async Task AFileOpenedBeforeAnyConnectionStartsInAGapAsync()
	{
		DanmakuFileConnection state = new(_time);

		using (Assert.Multiple())
		{
			await Assert.That(state.StartOfNewFile()).IsEqualTo(new DanmakuFileConnection.FileStart.Disconnected());
			await Assert.That(state.LoginNoticeDueIn).IsNull();
			await Assert.That(state.IsLoginNoticeWaitOver).IsFalse();
		}
	}

	[Test]
	public async Task TheLoginNoticeIsAwaitedForTheWaitAfterTheConnectionAndNoLongerAsync()
	{
		DanmakuFileConnection state = new(_time);
		_time.Advance(TimeSpan.FromMinutes(1));
		state.OnConnected(Anonymous);
		List<(TimeSpan? DueIn, bool IsOver)> observed = [(state.LoginNoticeDueIn, state.IsLoginNoticeWaitOver)];

		_time.Advance(HalfSecond);
		observed.Add((state.LoginNoticeDueIn, state.IsLoginNoticeWaitOver));
		_time.Advance(DanmakuFileConnection.LoginNoticeWait - HalfSecond - Tick);
		observed.Add((state.LoginNoticeDueIn, state.IsLoginNoticeWaitOver));
		_time.Advance(Tick);
		observed.Add((state.LoginNoticeDueIn, state.IsLoginNoticeWaitOver));
		_time.Advance(TimeSpan.FromSeconds(1));
		observed.Add((state.LoginNoticeDueIn, state.IsLoginNoticeWaitOver));

		(TimeSpan? DueIn, bool IsOver)[] expected = [(DanmakuFileConnection.LoginNoticeWait, false), (DanmakuFileConnection.LoginNoticeWait - HalfSecond, false), (Tick, false), (TimeSpan.Zero, true), (TimeSpan.Zero, true)];
		await Assert.That(observed).IsEquivalentTo(expected, CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFileOpenedWhileTheLoginNoticeIsAwaitedWaitsForTheConnectionAsync()
	{
		DanmakuFileConnection state = new(_time);
		state.OnConnected(Anonymous);
		DanmakuFileConnection.FileStart first = state.StartOfNewFile();
		_ = state.TakePendingConnection();
		state.Confirm(Anonymous, false);

		// 没断开就又认证了一次，旧的连接要等新的确定之后才换掉
		state.OnConnected(LoggedIn);
		DanmakuFileConnection.FileStart again = state.StartOfNewFile();

		using (Assert.Multiple())
		{
			await Assert.That(first).IsEqualTo(new DanmakuFileConnection.FileStart.AwaitingConnection());
			await Assert.That(again).IsEqualTo(new DanmakuFileConnection.FileStart.AwaitingConnection());
			await Assert.That(state.Connection).IsSameReferenceAs(Anonymous);
		}
	}

	[Test]
	public async Task AFileOpenedWhileTheConnectionIsBeingPlacedStartsAsBeforeItAsync()
	{
		DanmakuFileConnection state = new(_time);
		state.OnConnected(Anonymous);

		DanmakuMessage.Connected? taken = state.TakePendingConnection();
		bool isStillAwaited = state.PendingConnection is not null || state.LoginNoticeDueIn is not null;
		DanmakuFileConnection.FileStart whilePlacingFirst = state.StartOfNewFile();
		state.Confirm(Anonymous, true);
		state.OnConnected(LoggedIn);
		_ = state.TakePendingConnection();
		DanmakuFileConnection.FileStart whilePlacingSecond = state.StartOfNewFile();
		state.Confirm(LoggedIn, false);

		using (Assert.Multiple())
		{
			await Assert.That(taken).IsSameReferenceAs(Anonymous);
			await Assert.That(isStillAwaited).IsFalse();
			await Assert.That(whilePlacingFirst).IsEqualTo(new DanmakuFileConnection.FileStart.Disconnected());
			await Assert.That(whilePlacingSecond).IsEqualTo(new DanmakuFileConnection.FileStart.Connected(true, true));
			await Assert.That(state.StartOfNewFile()).IsEqualTo(new DanmakuFileConnection.FileStart.Connected(false, false));
			await Assert.That(state.TakePendingConnection()).IsNull();
		}
	}

	[Test]
	public async Task ALoginNoticeAfterAnUnmaskedConnectionIsCorrectedOnceAsync()
	{
		DanmakuFileConnection state = new(_time);
		state.Confirm(Anonymous, false);
		DanmakuMessage.Connected? toCorrect = state.UnmaskedConnection;
		DanmakuFileConnection.FileStart beforeMasking = state.StartOfNewFile();

		state.Mask();

		using (Assert.Multiple())
		{
			await Assert.That(toCorrect).IsSameReferenceAs(Anonymous);
			await Assert.That(beforeMasking).IsEqualTo(new DanmakuFileConnection.FileStart.Connected(true, false));
			await Assert.That(state.UnmaskedConnection).IsNull();
			await Assert.That(state.IsMasked).IsTrue();
			await Assert.That(state.StartOfNewFile()).IsEqualTo(new DanmakuFileConnection.FileStart.Connected(true, true));
		}
	}

	[Test]
	public async Task AConnectionConfirmedAsMaskedNeedsNoCorrectionAsync()
	{
		DanmakuFileConnection state = new(_time);

		state.Confirm(Anonymous, true);

		using (Assert.Multiple())
		{
			await Assert.That(state.UnmaskedConnection).IsNull();
			await Assert.That(state.IsMasked).IsTrue();
		}
	}

	[Test]
	public async Task ADisconnectionForgetsTheConnectionAndTheMaskAsync()
	{
		DanmakuFileConnection state = new(_time);
		state.Confirm(Anonymous, true);

		state.OnDisconnected();

		using (Assert.Multiple())
		{
			await Assert.That(state.Connection).IsNull();
			await Assert.That(state.IsMasked).IsFalse();
			await Assert.That(state.UnmaskedConnection).IsNull();
			await Assert.That(state.StartOfNewFile()).IsEqualTo(new DanmakuFileConnection.FileStart.Disconnected());
		}
	}
}
