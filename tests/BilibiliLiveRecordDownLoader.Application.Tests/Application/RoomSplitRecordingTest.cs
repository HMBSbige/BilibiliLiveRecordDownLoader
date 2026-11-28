using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Infrastructure.Recording;
using Microsoft.Extensions.Logging;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RoomSplitRecordingTest
{
	private const int FrameSize = 40 << 10;

	private static byte[] Start => [.. FlvSamples.Header, .. FlvSamples.Video(VideoStyle.Avc, VideoPacket.SequenceHeader, 0), .. Frame(VideoPacket.KeyFrame, 0)];

	[Test]
	[Arguments(true, null, 2)]
	[Arguments(true, false, 1)]
	[Arguments(false, true, 2)]
	public async Task TitleChangeWhileRecordingStartsANewFileAtTheNextKeyFrameAsync(bool global, bool? room, int expectedFiles, CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(new RecordingMediaTools(), cancellationToken);
		await loop.UpdateConfigAsync(static config => config with { SplitMode = RecordingSplitMode.None });
		StreamRequest stream = await StartRecordingAsync(loop);

		await loop.UpdateConfigAsync(config => config with { SplitOnTitleChange = global });
		loop.Settings = loop.Settings with { SplitOnTitleChange = room };
		loop.Session.Handle(new DanmakuMessage.RoomChanged("new title", null, null));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 2000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.InterFrame, 2033));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 4000));
		await stream.EndAsync();

		string[] expected = expectedFiles is 2 ? ["20260101_000000.flv", "20260101_000000_1.flv"] : ["20260101_000000.flv"];
		await Assert.That(await RecordedFilesAfterTheAttemptAsync(loop)).IsEquivalentTo(expected, CollectionOrdering.Matching);
	}

	[Test]
	public async Task TitleChangeBeforeRecordingStartsDoesNotSplitAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(new RecordingMediaTools(), cancellationToken);
		await loop.UpdateConfigAsync(static config => config with
		{
			SplitMode = RecordingSplitMode.None,
			SplitOnTitleChange = true
		});

		loop.GoLive();
		StreamRequest stream = await loop.NextStreamAsync();
		loop.Session.Handle(new DanmakuMessage.RoomChanged("new title", null, null));
		await stream.AcceptAsync(Start);
		await stream.SendAndWaitAsync(Frame(VideoPacket.InterFrame, 33));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 2000));
		await stream.EndAsync();

		await Assert.That(await RecordedFilesAfterTheAttemptAsync(loop)).IsEquivalentTo(["20260101_000000.flv"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task FileStartedAfterATitleChangeIsNamedWithTheNewTitleAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(new RecordingMediaTools(), cancellationToken);
		await loop.UpdateConfigAsync(static config => config with
		{
			SplitMode = RecordingSplitMode.None,
			SplitOnTitleChange = true,
			IncludeTitleInFileName = true
		});
		StreamRequest stream = await StartRecordingAsync(loop);

		loop.Session.Handle(new DanmakuMessage.RoomChanged("updated title", null, null));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 2000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 4000));
		await stream.EndAsync();

		await Assert.That(await RecordedFilesAfterTheAttemptAsync(loop)).IsEquivalentTo(["20260101_000000_title.flv", "20260101_000000_updated title.flv"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task TitleInFileNameFollowsTheSettingWhenEachFileStartsAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(new RecordingMediaTools(), cancellationToken);
		await loop.UpdateConfigAsync(static config => config with { IncludeTitleInFileName = true });
		StreamRequest stream = await StartRecordingAsync(loop);

		await loop.UpdateConfigAsync(static config => config with { IncludeTitleInFileName = false });
		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));
		await stream.EndAsync();

		await Assert.That(await RecordedFilesAfterTheAttemptAsync(loop)).IsEquivalentTo(["20260101_000000_title.flv", "20260101_000101.flv"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task EachFileIsPostProcessedOnceFinishedWhileTheRecordingTimeKeepsRunningAsync(CancellationToken cancellationToken)
	{
		RecordingMediaTools mediaTools = new();
		TaskCompletionSource nextFileWritten = new(TaskCreationOptions.RunContinuationsAsynchronously);
		int files = 0;
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(mediaTools, cancellationToken, path => Interlocked.Increment(ref files) is 1 ? BilibiliLiveStreamConnection.CreateRecordingFile(path) : new FirstWriteFile(path, nextFileWritten));
		StreamRequest stream = await StartRecordingAsync(loop);
		ActiveRecordingDto? first = loop.Snapshot.Recording;

		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.InterFrame, 61_033));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));
		QueuedRemux finished = await WaitForRemuxAsync(loop, mediaTools, 1);

		await nextFileWritten.Task.WaitAsync(cancellationToken);
		ActiveRecordingDto? second = loop.Snapshot.Recording;

		await stream.EndAsync();
		QueuedRemux last = await WaitForRemuxAsync(loop, mediaTools, 2);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsNotNull();
			await Assert.That(second).IsEqualTo(first);
			await Assert.That(Directory.GetFiles(loop.RoomDirectory, "*.flv").Order(StringComparer.Ordinal)).IsEquivalentTo([finished.Source, last.Source], CollectionOrdering.Matching);
			await Assert.That(Path.GetFileNameWithoutExtension(last.Source)).IsEqualTo("20260101_000101");
		}
	}

	[Test]
	public async Task FileStillClosingWhenTheAttemptEndsIsPostProcessedOnceAfterClosingAndNothingFollowsAsync(CancellationToken cancellationToken)
	{
		RecordingMediaTools mediaTools = new();
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		StuckClosingFile? first = null;
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(mediaTools, cancellationToken, path => first is null ? first = new StuckClosingFile(path, release.Task) : BilibiliLiveStreamConnection.CreateRecordingFile(path));
		StreamRequest stream = await StartRecordingAsync(loop);
		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));

		loop.GoOffline();
		await stream.EndAsync();
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);
		await Task.Delay(200, cancellationToken);
		int remuxedWhileClosing = mediaTools.Remuxes.Count;
		DateTimeOffset? startedAt = loop.Snapshot.Recording?.StartedAt;
		release.SetResult();
		StuckClosingFile stuck = await Assert.That(first).IsNotNull();
		await stuck.Closed.WaitAsync(cancellationToken);
		await WaitForRemuxAsync(loop, mediaTools, 1);

		// 停下会结束录制循环，有没有开始新的一段要在停下之前看；多余的转封装要等后处理全部结束再看
		DateTimeOffset? startedAtAfterClosing = loop.Snapshot.Recording?.StartedAt;
		await loop.StopAsync();
		QueuedRemux finished = await Assert.That(mediaTools.Remuxes).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(remuxedWhileClosing).IsEqualTo(0);
			await Assert.That(Directory.GetFiles(loop.RoomDirectory, "*.flv")).IsEquivalentTo([finished.Source]);
			await Assert.That(startedAtAfterClosing).IsEqualTo(startedAt);
		}
	}

	[Test]
	public async Task FileThatStaysOpenIsLeftWithoutPostProcessingAsync(CancellationToken cancellationToken)
	{
		RecordingMediaTools mediaTools = new();
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		StuckClosingFile? first = null;
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(mediaTools, cancellationToken, path => first is null ? first = new StuckClosingFile(path, release.Task) : BilibiliLiveStreamConnection.CreateRecordingFile(path));
		StreamRequest stream = await StartRecordingAsync(loop);
		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));
		loop.GoOffline();
		await stream.EndAsync();
		await loop.WaitUntilAsync(static snapshot => snapshot.RecordStatus is RecordStatus.Idle);
		StuckClosingFile stuck = await Assert.That(first).IsNotNull();
		string skipped = $"{stuck.Name} is still being written, leaving it without post-processing";

		// 后处理等文件关闭时才开始计时，所以按步推进
		for (int step = 0; step < 10 && !loop.Logs.Any(log => log.Message == skipped); ++step)
		{
			loop.Time.Advance(TimeSpan.FromMinutes(1));
			await Task.Delay(50, cancellationToken);
		}

		release.SetResult();
		await stuck.Closed.WaitAsync(cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(loop.Logs).Contains(log => log is { Level: LogLevel.Warning } && log.Message == skipped);
			await Assert.That(mediaTools.Remuxes).IsEmpty();
		}
	}

	[Test]
	public async Task SplittingTurnedOnWhileRecordingSplitsTheCurrentRecordingAsync(CancellationToken cancellationToken)
	{
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(new RecordingMediaTools(), cancellationToken);
		await loop.UpdateConfigAsync(static config => config with { SplitMode = RecordingSplitMode.None });
		StreamRequest stream = await StartRecordingAsync(loop);

		await loop.UpdateConfigAsync(static config => config with { SplitMode = RecordingSplitMode.Duration });
		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.InterFrame, 61_033));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));
		await stream.EndAsync();

		await Assert.That(await RecordedFilesAfterTheAttemptAsync(loop)).IsEquivalentTo(["20260101_000000.flv", "20260101_000101.flv"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task ConversionFollowsTheSettingWhenEachFileIsFinishedAsync(CancellationToken cancellationToken)
	{
		RecordingMediaTools mediaTools = new();
		await using RecordingLoopHarness loop = RecordingLoopHarness.CreateSplitting(mediaTools, cancellationToken);
		await loop.UpdateConfigAsync(static config => config with { ConvertToMp4 = false });
		StreamRequest stream = await StartRecordingAsync(loop);
		loop.Time.Advance(TimeSpan.FromSeconds(61));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 61_000));
		await stream.SendAndWaitAsync(Frame(VideoPacket.KeyFrame, 63_000));

		await loop.WaitUntilAsync(() => Directory.GetFiles(loop.RoomDirectory, "*.flv").Length >= 2, "2 recordings exist");
		await loop.UpdateConfigAsync(static config => config with { ConvertToMp4 = true });
		await stream.EndAsync();
		await loop.StopAsync();
		QueuedRemux converted = await Assert.That(mediaTools.Remuxes).HasSingleItem();

		await Assert.That(Path.GetFileNameWithoutExtension(converted.Source)).IsEqualTo("20260101_000101");
	}

	private static async Task<StreamRequest> StartRecordingAsync(RecordingLoopHarness loop)
	{
		loop.GoLive();
		StreamRequest stream = await loop.NextStreamAsync();
		await stream.AcceptAsync(Start);
		await stream.SendAndWaitAsync(Frame(VideoPacket.InterFrame, 33));
		return stream;
	}

	private static async Task<string[]> RecordedFilesAfterTheAttemptAsync(RecordingLoopHarness loop)
	{
		_ = await loop.NextStreamAsync();
		return [.. Directory.GetFiles(loop.RoomDirectory, "*.flv").Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];
	}

	private static byte[] Frame(VideoPacket packet, uint timestamp)
	{
		return FlvSamples.PaddedVideo(packet, timestamp, FrameSize);
	}

	private static async Task<QueuedRemux> WaitForRemuxAsync(RecordingLoopHarness loop, RecordingMediaTools mediaTools, int count)
	{
		await loop.WaitUntilAsync(() => mediaTools.Remuxes.Count >= count, $"{count} remuxes are queued");
		return mediaTools.Remuxes.ElementAt(count - 1);
	}

	private sealed class FirstWriteFile(string path, TaskCompletionSource written) : FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read, Options = FileOptions.Asynchronous })
	{
		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
		{
			written.TrySetResult();
			return base.WriteAsync(buffer, cancellationToken);
		}
	}

	// 不缓冲，关闭卡住时数据也已经落盘
	private sealed class StuckClosingFile(string path, Task release) : FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read, Options = FileOptions.Asynchronous, BufferSize = 0 })
	{
		private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task Closed => _closed.Task;

		public override async ValueTask DisposeAsync()
		{
			await release;
			await base.DisposeAsync();
			_closed.TrySetResult();
		}
	}
}
