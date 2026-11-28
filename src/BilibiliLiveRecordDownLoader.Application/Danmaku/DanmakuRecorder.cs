using System.Diagnostics;
using System.Threading.Channels;

namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 房间唯一的弹幕写入者；等着归属确定的弹幕会挡住后面的工作，所以“关闭段”标记之前的弹幕都已经写进了那一段
/// 弹幕内容和观众信息只写进文件，不写日志
/// </summary>
internal sealed partial class DanmakuRecorder
{
	private static readonly TimeSpan AheadCheckInterval = TimeSpan.FromSeconds(1);

	private readonly TimeProvider _timeProvider;
	private readonly ILogger _logger;
	private readonly Action<bool> _onRecordingChanged;
	private readonly DanmakuFileConnection _fileConnection;
	private readonly RawDanmakuArchive _raw;
	private readonly DanmakuSinkWriter _writer;
	private readonly DanmakuSinkFiles _sinkFiles;
	private readonly DanmakuVideoSegments _segments;
	private DanmakuTextRun? _text;
	private bool _isRecording;

	public DanmakuRecorder(long roomId, IDanmakuFileStore files, IRecordingFileSystem fileSystem, TimeProvider timeProvider, ILogger logger, DanmakuReceiveOptions options, Action<bool> onRecordingChanged)
	{
		_timeProvider = timeProvider;
		_logger = logger;
		_onRecordingChanged = onRecordingChanged;
		_fileConnection = new DanmakuFileConnection(timeProvider);
		_raw = new RawDanmakuArchive(files, options, logger);
		_writer = new DanmakuSinkWriter(logger);
		_sinkFiles = new DanmakuSinkFiles(roomId, files, fileSystem, timeProvider, _fileConnection, _raw, _writer, logger);
		_segments = new DanmakuVideoSegments(_sinkFiles, _writer, _raw, _fileConnection, timeProvider, logger);
	}

	public bool IsWriting(string path)
	{
		return _sinkFiles.IsWriting(path);
	}

	private IEnumerable<DanmakuSink> OpenSinks => _segments.Sinks.OfType<DanmakuSink>().Concat(_text is { File: { } sink } ? [sink] : []);

	public async Task RunAsync(ChannelReader<DanmakuWork> reader, Action<DanmakuWork> onDequeued, CancellationToken cancellationToken)
	{
		try
		{
			while (await ReadAsync(reader, cancellationToken) is { } work)
			{
				onDequeued(work);

				try
				{
					await ProcessAsync(work, cancellationToken);
				}
				catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
				{
					LogWorkFailed(_logger, exception, work.GetType().Name);
				}
				finally
				{
					if (work is DanmakuWork.SegmentCompleted { Completion: var completion })
					{
						completion.TrySetResult(null);
					}
				}
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
		finally
		{
			while (reader.TryRead(out DanmakuWork? left))
			{
				if (left is DanmakuWork.SegmentCompleted { Completion: var completion })
				{
					completion.TrySetResult(null);
				}
			}

			await WriteAwaitedConnectionAsync();
			await _segments.EndAsync();
			await StopTextAsync();
			await _raw.EndSessionAsync();
		}
	}

	// 不按时间轴放置：录制已经结束，放置可能等不到结果
	private async Task WriteAwaitedConnectionAsync()
	{
		if (_fileConnection.PendingConnection is not { } connected)
		{
			return;
		}

		foreach (DanmakuSink sink in OpenSinks.Where(static sink => sink.AwaitsConnection).ToArray())
		{
			sink.AwaitsConnection = false;
			await _writer.WriteAsync(sink, new DanmakuRecord.Connection(sink.FromFileTime(TimeSpan.Zero), connected.IsAnonymous, false), CancellationToken.None);
		}

		await _raw.WriteAwaitedConnectionAsync(connected);
	}

	private async ValueTask<DanmakuWork?> ReadAsync(ChannelReader<DanmakuWork> reader, CancellationToken cancellationToken)
	{
		while (true)
		{
			if (reader.TryRead(out DanmakuWork? work))
			{
				return work;
			}

			TimeSpan? due = NextDue();

			if (due is null)
			{
				if (!await reader.WaitToReadAsync(cancellationToken))
				{
					return null;
				}

				continue;
			}

			if (due > TimeSpan.Zero)
			{
				using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
				Task<bool> readable = reader.WaitToReadAsync(wait.Token).AsTask();
				Task delay = Task.Delay(due.Value, _timeProvider, wait.Token);
				Task completed = await Task.WhenAny(readable, delay);
				await wait.CancelAsync();
				cancellationToken.ThrowIfCancellationRequested();

				if (completed == readable && !await readable)
				{
					return null;
				}

				// 可读通知异步送达，WhenAny 可能先看到到期；已经排进来的工作里可能有未登录通知，要先处理
				if (completed == readable || reader.TryPeek(out _))
				{
					continue;
				}
			}

			// 和处理工作一样出错只记日志：写入者停下的话队列不会完成，之后关闭段的请求只能等到超时
			try
			{
				await FlushDueAsync(cancellationToken);
				UpdateRecording();
			}
			catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
			{
				LogFlushFailed(_logger, exception);
			}
		}
	}

	private TimeSpan? NextDue()
	{
		TimeSpan? due = _text is { File: { IsFailed: false } text } ? text.Writer.FlushDueIn : null;

		foreach (DanmakuSink.Video? sink in _segments.Sinks)
		{
			if (sink is { IsFailed: false })
			{
				due = Min(due, sink.Writer.FlushDueIn);

				// 画面追上压着的记录时没有通知，只能定时检查
				if (sink.Ahead.Count > 0)
				{
					due = Min(due, AheadCheckInterval);
				}
			}
		}

		due = Min(due, _raw.FlushDueIn);
		due = Min(due, _fileConnection.LoginNoticeDueIn);

		return due;

		static TimeSpan? Min(TimeSpan? a, TimeSpan? b)
		{
			return (a, b) switch
			{
				({ } x, { } y) => x < y ? x : y,
				_ => a ?? b
			};
		}
	}

	private async Task FlushDueAsync(CancellationToken cancellationToken)
	{
		if (_fileConnection.IsLoginNoticeWaitOver)
		{
			await FlushConnectionAsync(false, cancellationToken);
		}

		foreach (DanmakuSink sink in OpenSinks.Where(static sink => !sink.IsFailed).ToArray())
		{
			if (sink is DanmakuSink.Video video)
			{
				await _writer.ReleaseAsync(video, null, cancellationToken);
			}

			await _writer.FlushIfDueAsync(sink, cancellationToken);
		}

		await _raw.FlushIfDueAsync(cancellationToken);
	}

	private async Task ProcessAsync(DanmakuWork work, CancellationToken cancellationToken)
	{
		// 原始的未登录通知排在解析出的之前；开播时开始记录常落在认证和通知之间，只开文件的工作也不急着写
		if (_fileConnection.PendingConnection is not null && work is not DanmakuWork.Received { Message: DanmakuMessage.LoginNotice or DanmakuMessage.Raw } && !OnlyOpensFiles(work))
		{
			await FlushConnectionAsync(false, cancellationToken);
		}

		switch (work)
		{
			case DanmakuWork.Received { Message: var message }:
			{
				await ReceiveAsync(message, cancellationToken);
				break;
			}
			case DanmakuWork.Disconnected { Time: var time }:
			{
				await DisconnectAsync(time, cancellationToken);
				break;
			}
			case DanmakuWork.TitleChanged changed:
			{
				await ChangeTitleAsync(changed.Title, changed.Timestamp, cancellationToken);
				break;
			}
			case DanmakuWork.VideoStarted started:
			{
				await StopTextAsync();
				await _segments.EndAsync();
				await _segments.StartAsync(started.Timeline, started.Run, started.Path, started.Timestamp, cancellationToken);
				break;
			}
			case DanmakuWork.SegmentStarted started:
			{
				await _segments.OnSegmentStartedAsync(started.Path, started.Timestamp, cancellationToken);
				break;
			}
			case DanmakuWork.SegmentCompleted completed:
			{
				completed.Completion.TrySetResult(await _segments.CompleteSegmentAsync(completed.Path));
				break;
			}
			case DanmakuWork.VideoEnded:
			{
				await _segments.EndAsync();
				break;
			}
			case DanmakuWork.TextOnlyStarted started:
			{
				await _segments.EndAsync();
				await StopTextAsync();
				DanmakuRunSettings settings = await started.Run.GetSettingsAsync(cancellationToken);

				if (settings.Profile.IsEnabled)
				{
					_text = new DanmakuTextRun(started.Run);
					_text.File = await _sinkFiles.OpenTextAsync(_text.Run, settings, started.Timestamp, null, cancellationToken);
				}

				break;
			}
			case DanmakuWork.TextOnlyStopped:
			{
				await StopTextAsync();
				break;
			}
			case DanmakuWork.SettingsChanged:
			{
				await _segments.ApplySettingsAsync(cancellationToken);
				break;
			}
			case DanmakuWork.SessionEnded:
			{
				await _raw.EndSessionAsync();
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}

		await _raw.WriteConnectionAsync(_fileConnection, cancellationToken);
		UpdateRecording();
	}

	// 开始视频或仅弹幕会先关掉正在写的文件，它们关闭前要写进连接记录
	private bool OnlyOpensFiles(DanmakuWork work)
	{
		return work switch
		{
			DanmakuWork.SegmentStarted => true,
			DanmakuWork.VideoStarted or DanmakuWork.TextOnlyStarted => !OpenSinks.Any(),
			DanmakuWork.Received or DanmakuWork.Disconnected or DanmakuWork.TitleChanged or DanmakuWork.SegmentCompleted or DanmakuWork.VideoEnded or DanmakuWork.TextOnlyStopped or DanmakuWork.SettingsChanged or DanmakuWork.SessionEnded => false
		};
	}

	private async Task ReceiveAsync(DanmakuMessage message, CancellationToken cancellationToken)
	{
		switch (message)
		{
			case DanmakuMessage.Connected connected:
			{
				_fileConnection.OnConnected(connected);
				await _raw.WriteConnectedAsync(connected, cancellationToken);
				break;
			}
			case DanmakuMessage.LoginNotice notice:
			{
				if (_fileConnection.PendingConnection is not null)
				{
					await FlushConnectionAsync(true, cancellationToken);
				}
				else if (_fileConnection.UnmaskedConnection is { } connection)
				{
					// 先补记再改 IsMasked，放置时新建的文件按补记之前的状态开头
					if (await PlaceAsync(notice.ReceivedAt.Timestamp, cancellationToken) is ({ } sink, var time))
					{
						await _writer.WriteAsync(sink, new DanmakuRecord.Connection(time, connection.IsAnonymous, true), cancellationToken);
					}

					_fileConnection.Mask();
				}

				break;
			}
			case DanmakuMessage.Raw raw:
			{
				await _raw.WriteAsync(raw, cancellationToken);
				break;
			}
			case DanmakuMessage.Comment or DanmakuMessage.SuperChat or DanmakuMessage.SuperChatDeleted or DanmakuMessage.Gift or DanmakuMessage.GuardBought:
			{
				// 暂停只停记弹幕，连接和标题照常记，恢复后文件里的状态才前后一致
				if (await PlaceAsync(message.ReceivedAt.Timestamp, cancellationToken) is ({ IsPaused: false } sink, var time) && DanmakuRecordPolicy.ToRecord(message, time, sink.Profile) is { } record)
				{
					await _writer.WriteAsync(sink, record, cancellationToken);
				}

				break;
			}
			case DanmakuMessage.LiveStarted or DanmakuMessage.LiveStopped or DanmakuMessage.RoomChanged:
			{
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}
	}

	private async Task FlushConnectionAsync(bool masked, CancellationToken cancellationToken)
	{
		// 放置之后才改 Connection：放置时新建的文件开头还是连接确定之前的状态，也不算在等连接记录
		if (_fileConnection.TakePendingConnection() is not { } connected)
		{
			return;
		}

		// 打开的文件都在等它时，接收时刻早于所有文件，不必放置
		DanmakuSink[] awaiting = [.. OpenSinks.Where(static sink => sink.AwaitsConnection)];
		bool isRawOpen = _raw.IsOpen;
		(DanmakuSink DanmakuSink, TimeSpan Time)? placed = awaiting.Length > 0 && OpenSinks.All(static sink => sink.AwaitsConnection) ? null : await PlaceAsync(connected.ReceivedAt.Timestamp, cancellationToken);
		_fileConnection.Confirm(connected, masked);
		await _raw.OnConnectionConfirmedAsync(isRawOpen, _fileConnection, cancellationToken);

		foreach (DanmakuSink sink in OpenSinks.Where(static sink => sink.GapStart is not null).ToArray())
		{
			await _writer.CloseGapAsync(sink, placed is ({ } target, var time) && ReferenceEquals(target, sink) ? time : null, cancellationToken);
		}

		foreach (DanmakuSink sink in awaiting)
		{
			sink.AwaitsConnection = false;

			if (placed is not ({ } target, _) || !ReferenceEquals(target, sink))
			{
				await _writer.WriteAsync(sink, new DanmakuRecord.Connection(sink.FromFileTime(TimeSpan.Zero), connected.IsAnonymous, masked), cancellationToken);
			}
		}

		if (placed is ({ } connectedSink, var connectedTime))
		{
			await _writer.WriteAsync(connectedSink, new DanmakuRecord.Connection(connectedTime, connected.IsAnonymous, masked), cancellationToken);
		}
	}

	private async Task DisconnectAsync(DanmakuReceiveTime time, CancellationToken cancellationToken)
	{
		if (_fileConnection.Connection is null)
		{
			return;
		}

		// 先放置再改状态：放置时新建的文件开头还连着
		(DanmakuSink DanmakuSink, TimeSpan Time)? placed = await PlaceAsync(time.Timestamp, cancellationToken);
		await _raw.WriteConnectionAsync(_fileConnection, cancellationToken);
		await _raw.WriteDisconnectedAsync(time.UtcTime, cancellationToken);

		_fileConnection.OnDisconnected();

		if (placed is ({ } sink, var position))
		{
			sink.GapStart ??= position;
		}
	}

	private async Task ChangeTitleAsync(string title, long timestamp, CancellationToken cancellationToken)
	{
		if (_text is { File: { } current } text)
		{
			DanmakuRunSettings settings = await text.Run.GetSettingsAsync(cancellationToken);

			if (settings.SplitOnTitleChange)
			{
				await CloseTextSinkAsync(current, _timeProvider.GetElapsedTime(current.StartTimestamp, timestamp));
				text.File = await _sinkFiles.OpenTextAsync(text.Run, settings, timestamp, title, cancellationToken);
				return;
			}
		}

		if (await PlaceAsync(timestamp, cancellationToken) is ({ } sink, var time) && !string.Equals(sink.Title, title, StringComparison.Ordinal))
		{
			sink.Title = title;
			await _writer.WriteAsync(sink, new DanmakuRecord.TitleChange(time, title), cancellationToken);
		}
	}

	private async ValueTask<(DanmakuSink DanmakuSink, TimeSpan Time)?> PlaceAsync(long timestamp, CancellationToken cancellationToken)
	{
		if (_text is { File: { } textSink })
		{
			TimeSpan elapsed = _timeProvider.GetElapsedTime(textSink.StartTimestamp, timestamp);
			return (textSink, elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero);
		}

		return await _segments.PlaceAsync(timestamp, cancellationToken);
	}

	private async Task StopTextAsync()
	{
		if (_text is { File: { } sink })
		{
			await CloseTextSinkAsync(sink, _timeProvider.GetElapsedTime(sink.StartTimestamp));
		}

		_text = null;
	}

	private async Task CloseTextSinkAsync(DanmakuSink.Text sink, TimeSpan duration)
	{
		if (_text is not null && ReferenceEquals(sink, _text.File))
		{
			_text.File = null;
		}

		await _sinkFiles.CloseAsync(sink, duration, null);
	}

	private void UpdateRecording()
	{
		bool isRecording = _text is { File: { IsFailed: false, IsPaused: false } };

		foreach (DanmakuSink.Video? sink in _segments.Sinks)
		{
			isRecording |= sink is { IsFailed: false, IsPaused: false };
		}

		if (isRecording != _isRecording)
		{
			_isRecording = isRecording;
			_onRecordingChanged(isRecording);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to handle {Work}")]
	private static partial void LogWorkFailed(ILogger logger, Exception exception, string work);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to flush danmaku on schedule")]
	private static partial void LogFlushFailed(ILogger logger, Exception exception);
}
