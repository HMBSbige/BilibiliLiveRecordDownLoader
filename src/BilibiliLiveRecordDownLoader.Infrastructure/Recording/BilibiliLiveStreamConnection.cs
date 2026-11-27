using BilibiliLive.Streams;
using MediaToolkit.Splitting;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Recording;

internal sealed partial class BilibiliLiveStreamConnection(LiveStreamSession session, StreamCandidate candidate, Func<string, Stream> createFile, TimeSpan drainTimeout, TimeProvider drainTimeProvider, TimeProvider timeProvider, ILogger logger) : ILiveStreamConnection
{
	private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);

	public Uri Source => session.Source;

	public async Task<StreamTransferResult> RecordAsync(RecordingTarget target, IRecordingTransferObserver observer, SplitControl split, CancellationToken cancellationToken)
	{
		TimeSpan idleTimeout = GetIdleTimeout(target.IdleTimeout, session.MaxSilence);

		// 录制中途也可能打开分段，所以不分段时同样按容器解析
		MediaSplitter splitter = CreateSplitter(candidate);
		TransferMeter received = new();
		TransferMeter written = new();
		AttemptGate gate = new();

		// 文件由写缓冲关闭，建好之后到交给写缓冲之前不能再有会出错的步骤
		Stream file = CreateOnDisk(() => createFile(target.FirstPath));
		RecordingTimeline timeline = new(target.FirstPath, timeProvider, idleTimeout);
		SegmentedOutput output = new(file, target.FirstPath, writer => new RecordingSegmenter(writer, splitter, split, timeProvider, logger, timeline), OpenNext, completed => gate.TryRun(() => observer.OnSegmentCompleted(completed)));
		observer.OnStarted(target.FirstPath, timeline, output.Closed);

		return await TransferAsync(CopyAsync, received, written, idleTimeout, observer, cancellationToken);

		async Task<StreamEndReason> CopyAsync(CancellationToken ct)
		{
			try
			{
				return await RecordingWriteBuffer.CopyAsync(session, output, received, written, drainTimeout, drainTimeProvider, ct);
			}
			finally
			{
				gate.Close();

				timeline.Close();
			}
		}

		(string Path, Stream File) OpenNext(SegmentStart start)
		{
			if (gate.IsClosed)
			{
				throw new OperationCanceledException(AttemptGate.ClosedMessage);
			}

			string next = target.ReserveNextPath(start.StartTime);
			Stream nextFile = CreateOnDisk(() => createFile(next));

			// 观察者知道新文件之后时间轴才往里放弹幕；和关闭尝试在同一把锁里，关上之后不会再多出一段
			if (gate.TryRun(() =>
				{
					LogSplit(logger, start.Reason, next);
					observer.OnSegmentStarted(next);
					timeline.OpenSegment(start.Segment, next);
				}))
			{
				return (next, nextFile);
			}

			nextFile.Dispose();
			TryDeleteFile(next);
			throw new OperationCanceledException(AttemptGate.ClosedMessage);
		}
	}

	public async ValueTask DisposeAsync()
	{
		if (session.MissedSegments is > 0 and var missed)
		{
			LogSegmentsMissed(logger, missed, Source.Host);
		}

		await session.DisposeAsync();
	}

	internal static Stream CreateRecordingFile(string path)
	{
		return new FileStream
		(
			path,
			new FileStreamOptions
			{
				Mode = FileMode.CreateNew,
				Access = FileAccess.Write,
				Share = FileShare.Read,
				Options = FileOptions.Asynchronous,
				BufferSize = 1 << 20
			}
		);
	}

	internal static MediaSplitter CreateSplitter(StreamCandidate candidate)
	{
		return (candidate.Protocol, candidate.Format) switch
		{
			(StreamProtocol.HttpHls, StreamFormat.Fmp4) => new Fmp4HlsSplitter(),
			(StreamProtocol.HttpHls, _) => new TsHlsSplitter(),
			(StreamProtocol.HttpStream, _) => new FlvSplitter()
		};
	}

	internal static TimeSpan GetIdleTimeout(TimeSpan configured, TimeSpan? maxSilence)
	{
		return maxSilence + SampleInterval is { } silence && silence > configured ? silence : configured;
	}

	private static T CreateOnDisk<T>(Func<T> create)
	{
		try
		{
			return create();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			throw new RecordingWriteException(exception);
		}
	}

	private void TryDeleteFile(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogDeleteFailed(logger, exception, path);
		}
	}

	private async Task<StreamTransferResult> TransferAsync(Func<CancellationToken, Task<StreamEndReason>> transfer, TransferMeter received, TransferMeter written, TimeSpan idleTimeout, IRecordingTransferObserver observer, CancellationToken cancellationToken)
	{
		using CancellationTokenSource transferCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		Task<(bool IsIdle, TimeSpan ActiveDuration, TimeSpan WrittenDuration)> watchdog = WatchAsync(received, written, idleTimeout, observer, transferCancellation);
		StreamEndReason reason = default;
		Exception? failure = null;
		(bool IsIdle, TimeSpan ActiveDuration, TimeSpan WrittenDuration) watched;

		try
		{
			reason = await transfer(transferCancellation.Token);
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			failure = exception;
		}
		finally
		{
			await transferCancellation.CancelAsync();
			watched = await watchdog;
		}

		// 磁盘卡住时网络读取也会停下而触发空闲超时，这时写盘失败才是原因
		RecordingEnd end = (failure, watched.IsIdle) switch
		{
			(RecordingWriteException writeFailure, _) => new RecordingEnd.WriteFailed(writeFailure, watched.WrittenDuration),
			(_, true) => new RecordingEnd.Idle(idleTimeout),
			(null, false) => new RecordingEnd.Completed(reason),
			({ } exception, false) => new RecordingEnd.Faulted(exception)
		};

		return new StreamTransferResult(end, watched.ActiveDuration);
	}

	private async Task<(bool IsIdle, TimeSpan ActiveDuration, TimeSpan WrittenDuration)> WatchAsync(TransferMeter received, TransferMeter written, TimeSpan idleTimeout, IRecordingTransferObserver observer, CancellationTokenSource transfer)
	{
		using PeriodicTimer timer = new(SampleInterval, timeProvider);
		long startTimestamp = timeProvider.GetTimestamp();
		long lastTimestamp = startTimestamp;
		long? lastReceivedTimestamp = null;
		long? lastWrittenTimestamp = null;
		TimeSpan idle = TimeSpan.Zero;
		bool isIdle = false;

		try
		{
			while (await timer.WaitForNextTickAsync(transfer.Token))
			{
				long timestamp = timeProvider.GetTimestamp();
				TimeSpan elapsed = timeProvider.GetElapsedTime(lastTimestamp, timestamp);
				lastTimestamp = timestamp;

				long bytes = received.TakePending();
				observer.OnSpeedChanged(bytes / elapsed.TotalSeconds);

				if (written.TakePending() > 0)
				{
					lastWrittenTimestamp = timestamp;
				}

				if (bytes > 0)
				{
					idle = TimeSpan.Zero;
					lastReceivedTimestamp = timestamp;
				}
				else
				{
					idle += elapsed;
				}

				if (idle >= idleTimeout)
				{
					isIdle = true;
					await transfer.CancelAsync();
					break;
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
		finally
		{
			observer.OnSpeedChanged(0);
		}

		if (!isIdle)
		{
			long timestamp = timeProvider.GetTimestamp();

			if (received.TakePending() > 0)
			{
				lastReceivedTimestamp = timestamp;
			}

			if (written.TakePending() > 0)
			{
				lastWrittenTimestamp = timestamp;
			}
		}

		return (isIdle, ElapsedUntil(lastReceivedTimestamp), ElapsedUntil(lastWrittenTimestamp));

		TimeSpan ElapsedUntil(long? timestamp)
		{
			return timestamp is { } end ? timeProvider.GetElapsedTime(startTimestamp, end) : TimeSpan.Zero;
		}
	}

	// 排空超时后写盘端还在后台换文件，尝试结束之后它不能再通知观察者；检查和通知在同一把锁里
	private sealed class AttemptGate
	{
		public const string ClosedMessage = "The recording attempt has ended.";

		private readonly Lock _lock = new();
		private bool _isClosed;

		public bool IsClosed
		{
			get
			{
				lock (_lock)
				{
					return _isClosed;
				}
			}
		}

		public bool TryRun(Action action)
		{
			lock (_lock)
			{
				if (_isClosed)
				{
					return false;
				}

				action();
				return true;
			}
		}

		public void Close()
		{
			lock (_lock)
			{
				_isClosed = true;
			}
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "{Count} HLS segments from {Host} left the playlist before they could be downloaded")]
	private static partial void LogSegmentsMissed(ILogger logger, long count, string host);

	[LoggerMessage(Level = LogLevel.Information, Message = "Splitting the recording ({Reason}), continuing in {Path}")]
	private static partial void LogSplit(ILogger logger, SplitReason reason, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete {Path}")]
	private static partial void LogDeleteFailed(ILogger logger, Exception exception, string path);
}
