using System.Diagnostics;
using System.Threading.Channels;

namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 房间唯一的弹幕写入者；等着归属确定的弹幕会挡住后面的工作，所以“关闭段”标记之前的弹幕都已经写进了那一段
/// 弹幕内容和观众信息只写进文件，不写日志
/// </summary>
internal sealed partial class DanmakuRecorder(long roomId, IDanmakuFileStore files, IRecordingFileSystem fileSystem, TimeProvider timeProvider, ILogger logger, DanmakuReceiveOptions options, Action<bool> onRecordingChanged)
{
	private static readonly TimeSpan AheadCheckInterval = TimeSpan.FromSeconds(1);

	private const int CompletedCapacity = 32;

	private readonly OrderedDictionary<string, DanmakuSink.Video?> _videoSinks = new(StringComparer.Ordinal);
	private readonly HashSet<string> _closedVideoPaths = new(StringComparer.Ordinal);
	private readonly Dictionary<string, DanmakuSegment?> _completed = new(StringComparer.Ordinal);
	private readonly Queue<string> _completedOrder = new();
	private readonly DanmakuOpenFiles _openFiles = new();
	private readonly DanmakuFileConnection _fileConnection = new(timeProvider);
	private readonly RawDanmakuArchive _raw = new(files, options, logger);
	private DanmakuVideoRun? _video;
	private DanmakuTextRun? _text;
	private bool _isRecording;

	public bool IsWriting(string path)
	{
		return _openFiles.Contains(path);
	}

	private IEnumerable<DanmakuSink> OpenSinks => _videoSinks.Values.OfType<DanmakuSink>().Concat(_text is { File: { } sink } ? [sink] : []);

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
					LogWorkFailed(logger, exception, work.GetType().Name);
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
			await EndVideoAsync();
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
			await WriteAsync(sink, new DanmakuRecord.Connection(FromFileTime(sink, TimeSpan.Zero), connected.IsAnonymous, false), CancellationToken.None);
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
				Task delay = Task.Delay(due.Value, timeProvider, wait.Token);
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
				LogFlushFailed(logger, exception);
			}
		}
	}

	private TimeSpan? NextDue()
	{
		TimeSpan? due = _text is { File: { IsFailed: false } text } ? text.Writer.FlushDueIn : null;

		foreach (DanmakuSink.Video? sink in _videoSinks.Values)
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
				await ReleaseAsync(video, null, cancellationToken);
			}

			await GuardAsync(sink, sink.Writer.FlushIfDueAsync(cancellationToken));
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
				await EndVideoAsync();
				DanmakuRunSettings settings = await started.Run.GetSettingsAsync(cancellationToken);
				_video = new DanmakuVideoRun(started.Timeline, started.Run, settings);
				await StartSegmentAsync(started.Path, started.Timestamp, cancellationToken);
				break;
			}
			case DanmakuWork.SegmentStarted started:
			{
				if (_video is { } video)
				{
					video.Settings = await video.Run.GetSettingsAsync(cancellationToken);
					await StartSegmentAsync(started.Path, started.Timestamp, cancellationToken);
				}

				break;
			}
			case DanmakuWork.SegmentCompleted completed:
			{
				completed.Completion.TrySetResult(await CompleteSegmentAsync(completed.Path));
				break;
			}
			case DanmakuWork.VideoEnded:
			{
				await EndVideoAsync();
				break;
			}
			case DanmakuWork.TextOnlyStarted started:
			{
				await EndVideoAsync();
				await StopTextAsync();
				DanmakuRunSettings settings = await started.Run.GetSettingsAsync(cancellationToken);

				if (settings.Profile.IsEnabled)
				{
					_text = new DanmakuTextRun(started.Run);
					_text.File = await OpenTextSinkAsync(_text, settings, started.Timestamp, null, cancellationToken);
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
				await ApplySettingsAsync(cancellationToken);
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
						await WriteAsync(sink, new DanmakuRecord.Connection(time, connection.IsAnonymous, true), cancellationToken);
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
					await WriteAsync(sink, record, cancellationToken);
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
			await CloseGapAsync(sink, placed is ({ } target, var time) && ReferenceEquals(target, sink) ? time : null, cancellationToken);
		}

		foreach (DanmakuSink sink in awaiting)
		{
			sink.AwaitsConnection = false;

			if (placed is not ({ } target, _) || !ReferenceEquals(target, sink))
			{
				await WriteAsync(sink, new DanmakuRecord.Connection(FromFileTime(sink, TimeSpan.Zero), connected.IsAnonymous, masked), cancellationToken);
			}
		}

		if (placed is ({ } connectedSink, var connectedTime))
		{
			await WriteAsync(connectedSink, new DanmakuRecord.Connection(connectedTime, connected.IsAnonymous, masked), cancellationToken);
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
				await CloseSinkAsync(current, timeProvider.GetElapsedTime(current.StartTimestamp, timestamp), null);
				text.File = await OpenTextSinkAsync(text, settings, timestamp, title, cancellationToken);
				return;
			}
		}

		if (await PlaceAsync(timestamp, cancellationToken) is ({ } sink, var time) && !string.Equals(sink.Title, title, StringComparison.Ordinal))
		{
			sink.Title = title;
			await WriteAsync(sink, new DanmakuRecord.TitleChange(time, title), cancellationToken);
		}
	}

	private async ValueTask<(DanmakuSink DanmakuSink, TimeSpan Time)?> PlaceAsync(long timestamp, CancellationToken cancellationToken)
	{
		if (_text is { File: { } textSink })
		{
			TimeSpan elapsed = timeProvider.GetElapsedTime(textSink.StartTimestamp, timestamp);
			return (textSink, elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero);
		}

		if (_video is not { } video || await video.Timeline.PlaceAsync(timestamp, cancellationToken) is not { } position)
		{
			return null;
		}

		if (_closedVideoPaths.Contains(position.Path))
		{
			++video.LateCount;
			return null;
		}

		// 写盘端已经开始新的一段、段开始的通知还排在后面，或者段中途才打开录弹幕；画面开头的时刻从这一条的位置往回推
		DanmakuSink.Video? sink = _videoSinks.TryGetValue(position.Path, out DanmakuSink.Video? known) ? known : await AddVideoSinkAsync(video, position.Path, timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(timestamp) - position.Time, cancellationToken);
		return sink is { IsFailed: false } ? (sink, position.Time) : null;
	}

	// timestamp 是录制换到这个文件的时刻，处理到时可能已经过了一会儿
	private async Task StartSegmentAsync(string path, long timestamp, CancellationToken cancellationToken)
	{
		if (_video is not { } video)
		{
			return;
		}

		if (!_videoSinks.ContainsKey(path) && !_closedVideoPaths.Contains(path))
		{
			await AddVideoSinkAsync(video, path, timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(timestamp), cancellationToken);
		}

		if (!video.Settings.Profile.IsEnabled)
		{
			await _raw.CloseAsync();
		}
	}

	// 没录弹幕的段也登记，又打开录弹幕之前不再为它建文件；start 是画面开头对应的本地时刻
	private async Task<DanmakuSink.Video?> AddVideoSinkAsync(DanmakuVideoRun video, string path, DateTimeOffset start, CancellationToken cancellationToken)
	{
		DanmakuSink.Video? sink = video.Settings.Profile.IsEnabled ? await OpenVideoSinkAsync(video, path, start, cancellationToken) : null;

		// DeliverSpillAsync 按登记的先后找下一段，先登记
		_videoSinks[path] = sink;
		await DeliverSpillAsync();
		return sink;
	}

	private async Task<DanmakuSegment?> CompleteSegmentAsync(string path)
	{
		_closedVideoPaths.Add(path);

		if (_videoSinks.Remove(path, out DanmakuSink.Video? sink))
		{
			DanmakuSegment? segment = await CloseVideoSinkAsync(path, sink);
			await DeliverSpillAsync();
			return segment;
		}

		return _completed.GetValueOrDefault(path);
	}

	private async Task EndVideoAsync()
	{
		if (_video is not { } video)
		{
			return;
		}

		while (_videoSinks.Count > 0)
		{
			(string path, DanmakuSink.Video? sink) = _videoSinks.GetAt(0);
			_videoSinks.RemoveAt(0);
			await CloseVideoSinkAsync(path, sink);
			await DeliverSpillAsync();
		}

		if (video.LateCount > 0)
		{
			LogLateDanmaku(logger, video.LateCount);
		}

		if (video.NoNextFileCount > 0)
		{
			LogNoNextFile(logger, video.NoNextFileCount);
		}

		if (video.Spill.Count > 0)
		{
			LogBeyondEnd(logger, video.Spill.Count);
		}

		_closedVideoPaths.Clear();
		_video = null;
	}

	private async Task<DanmakuSegment?> CloseVideoSinkAsync(string path, DanmakuSink.Video? sink)
	{
		DanmakuSegment? segment = sink is null ? null : await CloseSinkAsync(sink, sink.GetDuration(), sink.Run.Timeline.GetResolution(sink.VideoPath));
		Remember(path, segment);
		return segment;
	}

	private async Task StopTextAsync()
	{
		if (_text is { File: { } sink })
		{
			await CloseSinkAsync(sink, timeProvider.GetElapsedTime(sink.StartTimestamp), null);
		}

		_text = null;
	}

	// 关了录弹幕时文件只暂停、到段结束才关闭，后处理要拿到整段的时长
	private async Task ApplySettingsAsync(CancellationToken cancellationToken)
	{
		if (_video is not { } video)
		{
			return;
		}

		bool wasEnabled = video.Settings.Profile.IsEnabled;
		video.Settings = await video.Run.GetSettingsAsync(cancellationToken);
		bool isEnabled = video.Settings.Profile.IsEnabled;

		foreach ((string path, DanmakuSink.Video? sink) in _videoSinks.ToArray())
		{
			if (sink is not null)
			{
				sink.IsPaused = !isEnabled;
			}
			else if (isEnabled)
			{
				_videoSinks.Remove(path);
			}
		}

		if (!isEnabled)
		{
			await _raw.CloseAsync();
		}
		else if (!wasEnabled)
		{
			await _raw.ReopenAsync(video.Settings.Profile.SaveRaw, _fileConnection);
		}
	}

	private async Task<DanmakuSink.Video?> OpenVideoSinkAsync(DanmakuVideoRun video, string videoPath, DateTimeOffset start, CancellationToken cancellationToken)
	{
		string stem = RecordingFileLayout.GetStem(videoPath);
		DanmakuRunSettings settings = video.Settings;
		DanmakuFileHeader header = video.Run.CreateHeader() with { RecordStartTime = start, Offset = settings.Profile.Offset };
		return await OpenSinkAsync(stem, header, settings, (path, writer) => new DanmakuSink.Video(path, writer, settings.Profile, video, videoPath), cancellationToken);
	}

	// 只交给紧接着的一段，时间已经按它换算；它没有弹幕文件时丢掉，不能顺延到更后面的段
	private async Task DeliverSpillAsync()
	{
		if (_video is not { Spill.Count: > 0 } video || _videoSinks.Count is 0)
		{
			return;
		}

		if (_videoSinks.GetAt(0).Value is { } next)
		{
			next.Ahead.InsertRange(0, video.Spill);
			video.Spill.Clear();
			await ReleaseAsync(next, null, CancellationToken.None);
		}
		else
		{
			video.NoNextFileCount += video.Spill.Count;
			video.Spill.Clear();
		}
	}

	// start 是房间决定开始或换文件的时刻，处理到时可能已经过了一会儿；title 是换文件时的新标题
	private async Task<DanmakuSink.Text?> OpenTextSinkAsync(DanmakuTextRun text, DanmakuRunSettings settings, long start, string? title, CancellationToken cancellationToken)
	{
		DateTimeOffset startTime = timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(start);
		DanmakuFileHeader header = text.Run.CreateHeader();
		header = header with { Title = title ?? header.Title, RecordStartTime = startTime, Offset = TimeSpan.Zero };
		string stem;

		try
		{
			fileSystem.CreateDirectory(RecordingFileLayout.GetRoomDirectory(settings.RecordDirectory, roomId));
			stem = RecordingFileLayout.ReserveStem(settings.RecordDirectory, roomId, startTime, settings.IncludeTitleInFileName ? header.Title : null, next => !RecordingFileLayout.IsStemAvailable(next, fileSystem.FileExists));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogOpenFailed(logger, exception, RecordingFileLayout.GetRoomDirectory(settings.RecordDirectory, roomId));
			return null;
		}

		return await OpenSinkAsync(stem, header, settings, (path, writer) => new DanmakuSink.Text(path, writer, settings.Profile, start), cancellationToken);
	}

	private async Task<TSink?> OpenSinkAsync<TSink>(string stem, DanmakuFileHeader header, DanmakuRunSettings settings, Func<string, IDanmakuWriter, TSink> create, CancellationToken cancellationToken) where TSink : DanmakuSink
	{
		string path = stem + RecordingFileLayout.DanmakuExtension;
		header = header with { Version = AppVersion.Current };
		IDanmakuWriter writer;

		// 文件一建出来就可能被改写偏移，先登记再建
		bool isRegistered = _openFiles.TryAdd(path);

		try
		{
			writer = await files.CreateAsync(path, header, cancellationToken);
		}
		catch (Exception exception)
		{
			if (isRegistered)
			{
				_openFiles.Remove(path);
			}

			if (exception is not (IOException or UnauthorizedAccessException))
			{
				throw;
			}

			LogOpenFailed(logger, exception, path);
			return null;
		}

		LogFileStarted(logger, path);
		TSink sink = create(path, writer);
		sink.Title = header.Title;

		switch (_fileConnection.StartOfNewFile())
		{
			case DanmakuFileConnection.FileStart.AwaitingConnection:
			{
				sink.AwaitsConnection = true;
				break;
			}
			case DanmakuFileConnection.FileStart.Connected(var anonymous, var masked):
			{
				await WriteAsync(sink, new DanmakuRecord.Connection(FromFileTime(sink, TimeSpan.Zero), anonymous, masked), cancellationToken);
				break;
			}
			case DanmakuFileConnection.FileStart.Disconnected:
			{
				sink.GapStart = FromFileTime(sink, TimeSpan.Zero);
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}

		await _raw.OpenAsync(stem, settings.Profile.SaveRaw, _fileConnection);
		return sink;
	}

	private async Task<DanmakuSegment?> CloseSinkAsync(DanmakuSink sink, TimeSpan? duration, VideoResolution? resolution)
	{
		if (_text is not null && ReferenceEquals(sink, _text.File))
		{
			_text.File = null;
		}

		try
		{
			if (sink is DanmakuSink.Video video)
			{
				// 读不到时长时全部写出，剩下的都在这一段末尾之后，换算成下一段的时间
				TimeSpan end = duration ?? TimeSpan.MaxValue;
				await ReleaseAsync(video, end, CancellationToken.None);
				video.Run.Spill.AddRange(video.Ahead.Select(record => DanmakuSegmentTiming.ToNextSegment(record, end)));
				video.Ahead.Clear();
			}

			if (sink.GapStart is not null && !sink.IsFailed)
			{
				await CloseGapAsync(sink, duration is { } end ? FromFileTime(sink, end) : null, CancellationToken.None);

				if (sink is DanmakuSink.Video gapped)
				{
					await ReleaseAsync(gapped, TimeSpan.MaxValue, CancellationToken.None);
				}
			}

			await sink.Writer.DisposeAsync();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			if (!sink.IsFailed)
			{
				LogWriteFailed(logger, exception, sink.Path);
			}

			return null;
		}
		finally
		{
			// 最后几条写完、文件关上之后才能改写偏移
			_openFiles.Remove(sink.Path);
		}

		LogFileFinished(logger, sink.Path, sink.Writer.WrittenCount);
		return new DanmakuSegment(sink.Path, resolution, duration);
	}

	// end 为 null 时到这个文件已知的末尾
	private async Task CloseGapAsync(DanmakuSink sink, TimeSpan? end, CancellationToken cancellationToken)
	{
		if (sink.GapStart is not { } start)
		{
			return;
		}

		sink.GapStart = null;
		TimeSpan finish = end ?? sink switch
		{
			DanmakuSink.Video video => DanmakuSegmentTiming.GetGapEnd(video.GetDuration(), video.Profile.Offset, sink.LastTime),
			DanmakuSink.Text => sink.LastTime
		};

		if (finish > start)
		{
			await WriteAsync(sink, new DanmakuRecord.Gap(start, finish), cancellationToken);
		}
	}

	// 仅弹幕文件头里的偏移是 0，不用配置的偏移
	private static TimeSpan FromFileTime(DanmakuSink sink, TimeSpan time)
	{
		return sink switch
		{
			DanmakuSink.Video video => DanmakuSegmentTiming.FromFileTime(time, video.Profile.Offset),
			DanmakuSink.Text => time
		};
	}

	// 跟着视频的位置从最后到达的画面往后推，可能推过这一段最后一帧，先压着等画面追上或段关闭
	private async Task WriteAsync(DanmakuSink sink, DanmakuRecord record, CancellationToken cancellationToken)
	{
		if (sink.IsFailed)
		{
			return;
		}

		switch (sink)
		{
			case DanmakuSink.Text:
			{
				await WriteNowAsync(sink, record, cancellationToken);
				break;
			}
			case DanmakuSink.Video video:
			{
				video.Ahead.Add(record);
				await ReleaseAsync(video, null, cancellationToken);
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}
	}

	// end 为 null 时按这一段目前的时长，读不到时长时全部写出
	private async Task ReleaseAsync(DanmakuSink.Video sink, TimeSpan? end, CancellationToken cancellationToken)
	{
		// 前一段还没关时它的末尾可能还要接过来，先不写；还没登记的是最新的一段
		if (sink.Ahead.Count is 0 || end is null && HasOpenSinkBefore(sink))
		{
			return;
		}

		TimeSpan? limit = end ?? sink.GetDuration();
		int count = DanmakuSegmentTiming.CountWritable(sink.Ahead, sink.Profile.Offset, limit);

		// 中途抛出时也要移出，否则已交给写入器的记录在关闭这一段时会再写一遍
		try
		{
			for (int i = 0; i < count; ++i)
			{
				await WriteNowAsync(sink, sink.Ahead[i], cancellationToken);
			}
		}
		finally
		{
			sink.Ahead.RemoveRange(0, count);
		}
	}

	private bool HasOpenSinkBefore(DanmakuSink.Video sink)
	{
		foreach (DanmakuSink.Video? other in _videoSinks.Values)
		{
			if (ReferenceEquals(other, sink))
			{
				return false;
			}

			if (other is not null)
			{
				return true;
			}
		}

		return false;
	}

	private async Task WriteNowAsync(DanmakuSink sink, DanmakuRecord record, CancellationToken cancellationToken)
	{
		if (sink.IsFailed)
		{
			return;
		}

		sink.LastTime = record.Time > sink.LastTime ? record.Time : sink.LastTime;
		await GuardAsync(sink, sink.Writer.WriteAsync(record, cancellationToken));
	}

	// 失败后不再写这个文件，但待写内容留着，关闭时从原位置重写，让文件尽量以 </i> 结尾
	private async Task GuardAsync(DanmakuSink sink, ValueTask write)
	{
		try
		{
			await write;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			sink.IsFailed = true;
			LogWriteFailed(logger, exception, sink.Path);
		}
	}

	private void Remember(string path, DanmakuSegment? segment)
	{
		if (_completed.TryAdd(path, segment))
		{
			_completedOrder.Enqueue(path);

			if (_completedOrder.Count > CompletedCapacity)
			{
				_completed.Remove(_completedOrder.Dequeue());
			}
		}
	}

	private void UpdateRecording()
	{
		bool isRecording = _text is { File: { IsFailed: false, IsPaused: false } };

		foreach (DanmakuSink.Video? sink in _videoSinks.Values)
		{
			isRecording |= sink is { IsFailed: false, IsPaused: false };
		}

		if (isRecording != _isRecording)
		{
			_isRecording = isRecording;
			onRecordingChanged(isRecording);
		}
	}

	[LoggerMessage(Level = LogLevel.Information, Message = "Recording danmaku to {Path}")]
	private static partial void LogFileStarted(ILogger logger, string path);

	[LoggerMessage(Level = LogLevel.Information, Message = "Finished {Path} with {Count} records")]
	private static partial void LogFileFinished(ILogger logger, string path, long count);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create {Path}")]
	private static partial void LogOpenFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write {Path}, danmaku are no longer recorded to it")]
	private static partial void LogWriteFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku arrived after their file was closed and were left out")]
	private static partial void LogLateDanmaku(ILogger logger, long count);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku arrived after the last frame of the recording and were left out")]
	private static partial void LogBeyondEnd(ILogger logger, long count);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku past the end of a segment were left out because the next segment has no danmaku file")]
	private static partial void LogNoNextFile(ILogger logger, long count);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to handle {Work}")]
	private static partial void LogWorkFailed(ILogger logger, Exception exception, string work);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to flush danmaku on schedule")]
	private static partial void LogFlushFailed(ILogger logger, Exception exception);
}
