namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 跟着视频分段写的弹幕文件：按画面的位置放置记录，段开始或它的记录先到时建文件，段关闭时关文件并记下结果，越过段尾的记录交给紧接着的一段
/// 只由房间的弹幕写入者调用，不加锁
/// </summary>
internal sealed partial class DanmakuVideoSegments(DanmakuSinkFiles sinkFiles, DanmakuSinkWriter sinkWriter, RawDanmakuArchive raw, DanmakuFileConnection fileConnection, TimeProvider timeProvider, ILogger logger)
{
	private const int CompletedCapacity = 32;

	private readonly HashSet<string> _closedPaths = new(StringComparer.Ordinal);
	private readonly Dictionary<string, DanmakuSegment?> _completed = new(StringComparer.Ordinal);
	private readonly Queue<string> _completedOrder = new();
	private DanmakuVideoRun? _video;

	public IEnumerable<DanmakuSink.Video?> Sinks => _video is { } video ? video.Sinks.Values : [];

	public async Task StartAsync(IRecordingTimeline timeline, DanmakuRun run, string path, long timestamp, CancellationToken cancellationToken)
	{
		DanmakuRunSettings settings = await run.GetSettingsAsync(cancellationToken);
		_video = new DanmakuVideoRun(timeline, run, settings);
		await StartSegmentAsync(path, timestamp, cancellationToken);
	}

	public async Task OnSegmentStartedAsync(string path, long timestamp, CancellationToken cancellationToken)
	{
		if (_video is { } video)
		{
			video.Settings = await video.Run.GetSettingsAsync(cancellationToken);
			await StartSegmentAsync(path, timestamp, cancellationToken);
		}
	}

	public async ValueTask<(DanmakuSink.Video Sink, TimeSpan Time)?> PlaceAsync(long timestamp, CancellationToken cancellationToken)
	{
		if (_video is not { } video || await video.Timeline.PlaceAsync(timestamp, cancellationToken) is not { } position)
		{
			return null;
		}

		if (_closedPaths.Contains(position.Path))
		{
			++video.LateCount;
			return null;
		}

		// 写盘端已经开始新的一段、段开始的通知还排在后面，或者段中途才打开录弹幕；画面开头的时刻从这一条的位置往回推
		DanmakuSink.Video? sink = video.Sinks.TryGetValue(position.Path, out DanmakuSink.Video? known) ? known : await AddSinkAsync(video, position.Path, timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(timestamp) - position.Time, cancellationToken);
		return sink is { IsFailed: false } ? (sink, position.Time) : null;
	}

	public async Task<DanmakuSegment?> CompleteSegmentAsync(string path)
	{
		_closedPaths.Add(path);

		if (_video is { } video && video.Sinks.Remove(path, out DanmakuSink.Video? sink))
		{
			DanmakuSegment? segment = await CloseSinkAsync(path, sink);
			await DeliverSpillAsync();
			return segment;
		}

		return _completed.GetValueOrDefault(path);
	}

	public async Task EndAsync()
	{
		if (_video is not { } video)
		{
			return;
		}

		while (video.Sinks.Count > 0)
		{
			(string path, DanmakuSink.Video? sink) = video.Sinks.GetAt(0);
			video.Sinks.RemoveAt(0);
			await CloseSinkAsync(path, sink);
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

		_closedPaths.Clear();
		_video = null;
	}

	// 关了录弹幕时文件只暂停、到段结束才关闭，后处理要拿到整段的时长
	public async Task ApplySettingsAsync(CancellationToken cancellationToken)
	{
		if (_video is not { } video)
		{
			return;
		}

		bool wasEnabled = video.Settings.Profile.IsEnabled;
		video.Settings = await video.Run.GetSettingsAsync(cancellationToken);
		bool isEnabled = video.Settings.Profile.IsEnabled;

		foreach ((string path, DanmakuSink.Video? sink) in video.Sinks.ToArray())
		{
			if (sink is not null)
			{
				sink.IsPaused = !isEnabled;
			}
			else if (isEnabled)
			{
				video.Sinks.Remove(path);
			}
		}

		if (!isEnabled)
		{
			await raw.CloseAsync();
		}
		else if (!wasEnabled)
		{
			await raw.ReopenAsync(video.Settings.Profile.SaveRaw, fileConnection);
		}
	}

	// timestamp 是录制换到这个文件的时刻，处理到时可能已经过了一会儿
	private async Task StartSegmentAsync(string path, long timestamp, CancellationToken cancellationToken)
	{
		if (_video is not { } video)
		{
			return;
		}

		if (!video.Sinks.ContainsKey(path) && !_closedPaths.Contains(path))
		{
			await AddSinkAsync(video, path, timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(timestamp), cancellationToken);
		}

		if (!video.Settings.Profile.IsEnabled)
		{
			await raw.CloseAsync();
		}
	}

	// 没录弹幕的段也登记，又打开录弹幕之前不再为它建文件；start 是画面开头对应的本地时刻
	private async Task<DanmakuSink.Video?> AddSinkAsync(DanmakuVideoRun video, string path, DateTimeOffset start, CancellationToken cancellationToken)
	{
		DanmakuSink.Video? sink = video.Settings.Profile.IsEnabled ? await sinkFiles.OpenVideoAsync(video, path, start, cancellationToken) : null;

		// DeliverSpillAsync 按登记的先后找下一段，先登记
		video.Sinks[path] = sink;
		await DeliverSpillAsync();
		return sink;
	}

	private async Task<DanmakuSegment?> CloseSinkAsync(string path, DanmakuSink.Video? sink)
	{
		DanmakuSegment? segment = sink is null ? null : await sinkFiles.CloseAsync(sink, sink.GetDuration(), sink.Run.Timeline.GetResolution(sink.VideoPath));
		Remember(path, segment);
		return segment;
	}

	// 只交给紧接着的一段，时间已经按它换算；它没有弹幕文件时丢掉，不能顺延到更后面的段
	private async Task DeliverSpillAsync()
	{
		if (_video is not { Spill.Count: > 0 } video || video.Sinks.Count is 0)
		{
			return;
		}

		if (video.Sinks.GetAt(0).Value is { } next)
		{
			next.Ahead.InsertRange(0, video.Spill);
			video.Spill.Clear();
			await sinkWriter.ReleaseAsync(next, null, CancellationToken.None);
		}
		else
		{
			video.NoNextFileCount += video.Spill.Count;
			video.Spill.Clear();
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

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku arrived after their file was closed and were left out")]
	private static partial void LogLateDanmaku(ILogger logger, long count);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku arrived after the last frame of the recording and were left out")]
	private static partial void LogBeyondEnd(ILogger logger, long count);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Count} danmaku past the end of a segment were left out because the next segment has no danmaku file")]
	private static partial void LogNoNextFile(ILogger logger, long count);
}
