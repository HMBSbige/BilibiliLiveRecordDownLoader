using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RoomRecordingLoopTest
{
	private const string OfflineRoomInfo = """{"code":0,"data":{"by_room_ids":{"22907643":{"room_id":22907643,"uid":1,"uname":"streamer","title":"title","live_status":0}}}}""";

	private static async Task EndImmediatelyAsync(StreamRequest request)
	{
		await request.AcceptAsync();
		await request.EndAsync();
	}

	[Test]
	public async Task QuickFailuresTryTheNextHostThenTheNextCandidateWithoutWaitingAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		StreamRequest first = await loop.NextStreamAsync();
		await EndImmediatelyAsync(first);
		StreamRequest second = await loop.NextStreamAsync();
		await loop.RecordForAsync(second, TimeSpan.FromSeconds(10));
		StreamRequest third = await loop.NextStreamAsync();
		await third.AcceptAsync(false);
		await loop.WaitUntilAsync(static snapshot => snapshot.LastError is RoomProblem.StreamsUnavailable { Last.Host: "c.test" });

		using (Assert.Multiple())
		{
			await Assert.That((first.Host, second.Host, third.Host)).IsEqualTo(("a.test", "b.test", "c.test"));
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(1);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task EveryStreamOfAnUnverifiedBatchFailingWaitsTheReconnectDelayAsync(bool failsToOpen, CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		for (int i = 0; i < 3; ++i)
		{
			StreamRequest request = await loop.NextStreamAsync();

			if (failsToOpen)
			{
				request.Reject();
			}
			else
			{
				await EndImmediatelyAsync(request);
			}
		}

		(StreamRequest next, TimeSpan advanced) = await loop.AdvanceUntilNextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(advanced).IsGreaterThanOrEqualTo(RecordingLoopHarness.ReconnectDelay).And.IsLessThan(RecordingLoopHarness.ReconnectDelay * 2);
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(2);
		}
	}

	[Test]
	public async Task WaitingToReconnectShowsConnectingAndPostProcessesTheLastFileAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		for (int i = 0; i < 3; ++i)
		{
			await EndImmediatelyAsync(await loop.NextStreamAsync());
		}

		await loop.WaitUntilAsync(static snapshot => snapshot.LastError is RoomProblem.EndpointFailed { Host: "c.test" });
		await loop.WaitUntilAsync(() => Directory.GetFiles(loop.RoomDirectory, "*.flv").Length is 0, "every recording is post-processed");

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.RecordStatus).IsEqualTo(RecordStatus.Connecting);
			await Assert.That(loop.Snapshot.Recording).IsNull();
		}
	}

	[Test]
	public async Task EveryStreamFailingToOpenAfterTheRoomWentOfflineEndsTheRecordingAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		StreamRequest first = await loop.NextStreamAsync();
		loop.GoOffline();
		first.Reject();

		for (int i = 0; i < 2; ++i)
		{
			(await loop.NextStreamAsync()).Reject();
		}

		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.LiveStatus).IsEqualTo(LiveStatus.Idle);
			await Assert.That(loop.Snapshot.LastError).IsNull();
		}
	}

	[Test]
	public async Task DisconnectAfterALongRecordingStartsOverFromThePreferredHostWithTheSameUrlsAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await EndImmediatelyAsync(await loop.NextStreamAsync());
		StreamRequest healthy = await loop.NextStreamAsync();
		await loop.RecordForAsync(healthy, RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		StreamRequest next = await loop.NextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(healthy.Host).IsEqualTo("b.test");
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.StreamRequests.Last().Query).IsEqualTo("?sign=1");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(1);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task EveryStreamThatRecordedFailingRequestsNewUrlsWithoutWaitingAsync(bool failsToOpen, CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));

		for (int i = 0; i < 3; ++i)
		{
			StreamRequest request = await loop.NextStreamAsync();

			if (failsToOpen)
			{
				request.Reject();
			}
			else
			{
				await EndImmediatelyAsync(request);
			}
		}

		// 不推进时钟也等得到，说明没有等重连间隔
		StreamRequest next = await loop.NextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.StreamRequests.Last().Query).IsEqualTo("?sign=2");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(2);
		}
	}

	// 日志要记在房间的 logger 上，和房间的其他日志同一类别
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task EveryStreamThatRecordedFailingIsLoggedOnceByTheRoomAsync(bool failsToOpen, CancellationToken cancellationToken)
	{
		const string message = "The stream URLs that recorded before stopped working, requesting new ones";
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));

		for (int i = 0; i < 3; ++i)
		{
			StreamRequest request = await loop.NextStreamAsync();

			if (failsToOpen)
			{
				request.Reject();
			}
			else
			{
				await EndImmediatelyAsync(request);
			}
		}

		await loop.NextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(loop.Logs).HasSingleItem(static log => log is { Level: LogLevel.Information, Message: message, Exception: null });
			await Assert.That(loop.RecorderLogs).DoesNotContain(message);
		}
	}

	[Test]
	public async Task RejectedStreamOfARecordedBatchIsSignedAgainBeforeFallingBackAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		(await loop.NextStreamAsync()).Reject(HttpStatusCode.Forbidden);
		(await loop.NextStreamAsync()).Reject(HttpStatusCode.Forbidden);
		// 不推进时钟也等得到，说明没有等重连间隔
		StreamRequest next = await loop.NextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.StreamRequests.Last().Query).IsEqualTo("?sign=2");
			await Assert.That(loop.StreamRequests).DoesNotContain(static uri => uri.Host is "c.test");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(2);
		}
	}

	[Test]
	public async Task RejectedUrlOfARecordedBatchIsSignedAgainAfterTheNextRecordingAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		(await loop.NextStreamAsync()).Reject(HttpStatusCode.Forbidden);
		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		StreamRequest next = await loop.NextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.StreamRequests.Last().Query).IsEqualTo("?sign=2");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(2);
		}
	}

	[Test]
	public async Task DataStoppingBeforeTheThresholdIsAQuickFailureEvenIfTheConnectionLingersAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		StreamRequest first = await loop.NextStreamAsync();
		await loop.ReceiveForAsync(first, TimeSpan.FromSeconds(20));
		(StreamRequest next, _) = await loop.AdvanceUntilNextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(first.Host).IsEqualTo("a.test");
			await Assert.That(next.Host).IsEqualTo("b.test");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(1);
		}
	}

	[Test]
	public async Task NewUrlsFailingToOpenAfterTheOldOnesWereRejectedWaitAsTheStreamerBeingSilentAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);

		// 第一个地址被拒之前，离上次录到数据已经过了提醒门槛，算成线路卡住就会提醒；连接超时不能先到
		loop.Settings = loop.Settings with { StreamConnectTimeout = RecordingFaultTracker.StallThreshold * 2 };
		loop.GoLive();

		await loop.RecordForAsync(await loop.NextStreamAsync(), RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));

		for (int i = 0; i < 2; ++i)
		{
			StreamRequest rejected = await loop.NextStreamAsync();

			if (i is 0)
			{
				loop.Time.Advance(RecordingFaultTracker.StallThreshold);
			}

			rejected.Reject(HttpStatusCode.Forbidden);
		}

		for (int i = 0; i < 3; ++i)
		{
			(await loop.NextStreamAsync()).Reject();
		}

		(StreamRequest next, TimeSpan advanced) = await loop.AdvanceUntilNextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(advanced).IsGreaterThanOrEqualTo(RecordingLoopHarness.ReconnectDelay).And.IsLessThan(RecordingLoopHarness.ReconnectDelay * 2);
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(3);
			await Assert.That(loop.Notifications.Shown).IsEmpty();
		}
	}

	// 打不开流是预期内的结果，只记下原因和等多久再连，不附带异常
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task StreamThatCannotBeOpenedIsLoggedWithoutAnExceptionAsync(bool isListed, CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);

		if (!isListed)
		{
			loop.Streams = "[]";
		}

		loop.GoLive();

		if (isListed)
		{
			for (int i = 0; i < 3; ++i)
			{
				(await loop.NextStreamAsync()).Reject(HttpStatusCode.ServiceUnavailable);
			}
		}

		await loop.Time.WaitForDelayAsync(RecordingLoopHarness.ReconnectDelay, cancellationToken);
		string expected = isListed
			? "Recording failed, retrying in 00:00:06: None of the live stream endpoints could be opened, the last one failed with "
			: $"Recording failed, retrying in 00:00:06: Room {RecordingLoopHarness.RoomId} has no usable stream.";

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.LastError?.GetType()).IsEqualTo(isListed ? typeof(RoomProblem.StreamsUnavailable) : typeof(RoomProblem.NoStreamOffered));
			await Assert.That(loop.Logs).HasSingleItem(log => log is { Level: LogLevel.Error, Exception: null } && log.Message.StartsWith(expected, StringComparison.Ordinal));
		}
	}

	[Test]
	public async Task FailedCandidateRequestIsLoggedWithItsExceptionAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);

		// 查不了房间状态，房间仍按直播中重试，请求候选流却因为没在直播而失败
		loop.RoomInfo = static _ => new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
		loop.GoOffline();
		loop.Session.Apply(new LiveRoomInfo(RecordingLoopHarness.RoomId, 0, 1, "streamer", loop.Title, LiveStatus.Live));

		await loop.Time.WaitForDelayAsync(RecordingLoopHarness.ReconnectDelay, cancellationToken);

		await Assert.That(loop.Logs).HasSingleItem(static log => log is { Level: LogLevel.Error, Message: "Recording failed, retrying in 00:00:06", Exception: LivePlatformException });
	}

	[Test]
	[Arguments(false, "Recording ended: Room 22907643 has no usable stream.")]
	[Arguments(true, "Recording ended: None of the live stream endpoints could be opened, the last one failed with ")]
	public async Task StreamThatCannotBeOpenedAfterTheRoomWentOfflineIsLoggedAsTheEndAsync(bool isListed, string expected, CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);

		// 请求候选流时还在直播，打不开之后再查已经下播
		loop.RoomInfo = static _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OfflineRoomInfo, Encoding.UTF8, "application/json") };

		if (!isListed)
		{
			loop.Streams = "[]";
		}

		loop.GoLive();

		if (isListed)
		{
			for (int i = 0; i < 3; ++i)
			{
				(await loop.NextStreamAsync()).Reject();
			}
		}

		// 录制循环开始之前录制状态也是空闲，要等查到下播之后
		await loop.WaitUntilAsync(static snapshot => snapshot is { LiveStatus: LiveStatus.Idle, RecordStatus: RecordStatus.Idle });

		using (Assert.Multiple())
		{
			await Assert.That(loop.Logs).HasSingleItem(log => log.Level is LogLevel.Information && log.Message.StartsWith(expected, StringComparison.Ordinal));
			await Assert.That(loop.Snapshot.LastError).IsNull();
		}
	}

	[Test]
	public async Task QuickDiskWriteFailureWaitsAndRetriesTheSameHostAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken, static _ => new FakeFile(static _ => ValueTask.FromException(new IOException("disk full"))));
		loop.GoLive();

		StreamRequest first = await loop.NextStreamAsync();
		await first.AcceptAsync();
		await loop.WaitUntilAsync(static snapshot => snapshot.LastError is RoomProblem.WriteFailed { Failure: RecordingWriteFailure.SystemError { Message: "disk full" } });
		(StreamRequest next, TimeSpan advanced) = await loop.AdvanceUntilNextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(first.Host).IsEqualTo("a.test");
			await Assert.That(advanced).IsGreaterThanOrEqualTo(RecordingLoopHarness.ReconnectDelay).And.IsLessThan(RecordingLoopHarness.ReconnectDelay * 2);
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(1);
		}
	}

	[Test]
	public async Task DiskWriteFailureAfterALongRecordingWaitsAndStartsOverFromThePreferredHostWithTheSameUrlsAsync(CancellationToken cancellationToken)
	{
		FakeDisk disk = new();
		await using RecordingLoopHarness loop = new(cancellationToken, disk.CreateFile);
		loop.GoLive();

		await EndImmediatelyAsync(await loop.NextStreamAsync());
		StreamRequest healthy = await loop.NextStreamAsync();
		await loop.ReceiveForAsync(healthy, RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		disk.Fill();
		await healthy.SendAsync();
		(StreamRequest next, TimeSpan advanced) = await loop.AdvanceUntilNextStreamAsync();

		using (Assert.Multiple())
		{
			await Assert.That(healthy.Host).IsEqualTo("b.test");
			await Assert.That(advanced).IsGreaterThanOrEqualTo(RecordingLoopHarness.ReconnectDelay).And.IsLessThan(RecordingLoopHarness.ReconnectDelay * 2);
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.StreamRequests.Last().Query).IsEqualTo("?sign=1");
			await Assert.That(loop.PlayInfoRequests).IsEqualTo(1);
		}
	}

	[Test]
	public async Task DiskStallingUntilTheStreamLooksIdleIsAWriteFailureAsync(CancellationToken cancellationToken)
	{
		FakeDisk disk = new();
		disk.Stall();
		await using RecordingLoopHarness loop = new(cancellationToken, disk.CreateFile);
		loop.GoLive();

		StreamRequest stalled = await loop.NextStreamAsync();
		await stalled.AcceptAsync();
		Task streaming = stalled.StreamUntilClosedAsync();
		(StreamRequest next, TimeSpan advanced) = await loop.AdvanceUntilNextStreamAsync();
		await streaming;

		using (Assert.Multiple())
		{
			await Assert.That(advanced).IsGreaterThanOrEqualTo(loop.Settings.StreamIdleTimeout + RecordingLoopHarness.ReconnectDelay);
			await Assert.That(next.Host).IsEqualTo("a.test");
			await Assert.That(loop.Snapshot.LastError).IsEqualTo(new RoomProblem.WriteFailed(new RecordingWriteFailure.DrainTimedOut(TimeSpan.FromSeconds(1))));
		}
	}

	[Test]
	public async Task StreamEndingBecauseTheRoomWentOfflineIsNotAFailureAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		StreamRequest request = await loop.NextStreamAsync();
		await request.AcceptAsync();
		await request.CopyStarted;
		loop.GoOffline();
		await request.EndAsync();
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.LastError).IsNull();
			await Assert.That(loop.Snapshot.LiveStatus).IsEqualTo(LiveStatus.Idle);
		}
	}

	[Test]
	public async Task UserStoppingTheRecordingIsNotAFailureAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		StreamRequest request = await loop.NextStreamAsync();
		await request.AcceptAsync();
		await request.CopyStarted;
		loop.Settings = loop.Settings with { IsRecordingEnabled = false };
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.LastError).IsNull();
			await Assert.That(loop.Snapshot.Recording).IsNull();
		}
	}

	[Test]
	public async Task RecordingNormallyClearsTheEarlierFailureAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.GoLive();

		await EndImmediatelyAsync(await loop.NextStreamAsync());
		await loop.WaitUntilAsync(static snapshot => snapshot.LastError is RoomProblem.EndpointFailed { Host: "a.test" });
		StreamRequest healthy = await loop.NextStreamAsync();
		await loop.ReceiveForAsync(healthy, RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(1));
		loop.GoOffline();
		await healthy.EndAsync();
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);

		await Assert.That(loop.Snapshot.LastError).IsNull();
	}

	[Test]
	public async Task StoppingWhileTheDiskIsStuckIsNotAFailureAsync(CancellationToken cancellationToken)
	{
		FakeDisk disk = new();
		disk.Stall();
		await using RecordingLoopHarness loop = new(cancellationToken, disk.CreateFile);
		loop.GoLive();

		StreamRequest stuck = await loop.NextStreamAsync();
		await stuck.AcceptAsync();
		Task streaming = stuck.StreamUntilClosedAsync();

		await loop.WaitUntilAsync(() => disk.StuckWrites > 0, "a write is stuck on the disk");
		loop.Settings = loop.Settings with { IsRecordingEnabled = false };
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);
		await streaming;

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.LastError).IsNull();
			await Assert.That(loop.Logs.Where(static log => log.Level >= LogLevel.Error)).IsEmpty();
			await Assert.That(loop.Logs).Contains(static log => log.Exception is RecordingWriteException);
		}
	}

	[Test]
	public async Task OnlyRecordingDanmakuCountsAsRecordingAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		loop.Settings = loop.Settings with { IsDanmakuEnabled = true, IsRecordingEnabled = false };

		loop.GoLive();

		using (Assert.Multiple())
		{
			await Assert.That(loop.Snapshot.RecordStatus).IsEqualTo(RecordStatus.Idle);
			await Assert.That(loop.Session.IsRecording).IsTrue();
		}
	}

	[Test]
	public async Task LoopsStartedFromTheUIThreadDoNotRunOnItAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = new(cancellationToken);
		StoppedSynchronizationContext ui = new();

		ui.Run(() =>
		{
			loop.Session.Start();
			loop.GoLive();
		});
		StreamRequest request = await loop.NextStreamAsync();
		await request.AcceptAsync();
		await request.CopyStarted;
		ui.Run(() => loop.Settings = loop.Settings with { IsRecordingEnabled = false });
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);

		await loop.Session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

		await Assert.That(ui.Posted).IsEqualTo(0);
	}
}
