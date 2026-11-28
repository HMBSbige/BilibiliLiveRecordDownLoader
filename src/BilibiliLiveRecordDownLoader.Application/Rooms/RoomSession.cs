using System.Diagnostics.CodeAnalysis;

namespace BilibiliLiveRecordDownLoader.Application.Rooms;

internal sealed partial class RoomSession(RoomConfig settings, RoomSessionServices services, Action onChanged) : IRecordingLoopHost, IAsyncDisposable
{
	private readonly Lock _lock = new();
	private readonly CancellationTokenSource _lifetime = new();
	private readonly ILogger _logger = services.Logger.WithRoomScope(settings.RoomId);
	private readonly RoomNotifier _notifier = new(settings.RoomId, services.Notifications);
	private readonly LiveRoomState _room = new(settings.RoomId);
	private readonly RoomActivity _activity = new();
	private RoomConfig _settings = settings;
	private double _bytesPerSecond;
	private string? _recordingPath;
	private Task _recordingClosed = Task.CompletedTask;
	private SplitControl? _split;
	private ActiveRecordingDto? _activeRecording;
	private RoomProblem? _lastError;
	private Task _danmuTask = Task.CompletedTask;
	private CancellationTokenSource? _statusCancellation;
	private Task _statusTask = Task.CompletedTask;
	[SuppressMessage("Usage", "CA2213", Justification = "录制循环退出时释放，DisposeAsync 会等循环结束")]
	private CancellationTokenSource? _recordingCancellation;
	private Task _recordingTask = Task.CompletedTask;
	private bool _isStarted;
	private bool _disposed;

	public long RoomId { get; } = settings.RoomId;

	internal RoomDanmaku Danmaku { get; } = services.DanmakuFactory.Create(settings.RoomId, services.Logger.WithRoomScope(settings.RoomId), onChanged);

	public long ShortId
	{
		get
		{
			lock (_lock)
			{
				return _room.ShortId;
			}
		}
	}

	public bool IsRecording
	{
		get
		{
			lock (_lock)
			{
				return _activity.IsBusy;
			}
		}
	}

	// 查询房间信息之前取得，和应答一起交给 Apply
	public long DanmuVersion
	{
		get
		{
			lock (_lock)
			{
				return _room.DanmuVersion;
			}
		}
	}

	private RoomConfig Settings
	{
		get
		{
			lock (_lock)
			{
				return _settings;
			}
		}
	}

	RoomConfig IRecordingLoopHost.Settings => Settings;

	string? IRecordingLoopHost.Title
	{
		get
		{
			lock (_lock)
			{
				return _room.Title;
			}
		}
	}

	private string StreamerName
	{
		get
		{
			lock (_lock)
			{
				return _room.StreamerName;
			}
		}
	}

	string IRecordingLoopHost.StreamerName => StreamerName;

	public void Start()
	{
		lock (_lock)
		{
			if (_disposed || _isStarted)
			{
				return;
			}

			_isStarted = true;
			_danmuTask = RunDanmuLoopAsync(_lifetime.Token);
			_ = RestartStatusPolling();
		}
	}

	public RoomSnapshot GetSnapshot()
	{
		lock (_lock)
		{
			return new RoomSnapshot(_settings.ToDto(), _room.ShortId, _room.UserName, _room.Title, _room.LiveStatus, _activity.RecordStatus, _bytesPerSecond, _activeRecording, _lastError) { Danmaku = Danmaku.Snapshot };
		}
	}

	public void UpdateSettings(RoomConfig settings)
	{
		CancellationTokenSource? statusCancellation = null;

		lock (_lock)
		{
			RoomConfig previous = _settings;
			_settings = settings;

			// 弹幕重连间隔在下次重连时读取，不必为它断开弹幕连接
			if (_isStarted && previous.StatusCheckInterval != settings.StatusCheckInterval)
			{
				statusCancellation = RestartStatusPolling();
			}

			if (!settings.IsRecordingEnabled)
			{
				// 循环结束时在这把锁里释放它，所以在锁内取消；CancelAsync 不会在持锁的线程上内联执行收尾
				_ = _recordingCancellation?.CancelAsync();
			}

			if (previous.IsDanmakuEnabled != settings.IsDanmakuEnabled || previous.DanmakuOffset != settings.DanmakuOffset)
			{
				Danmaku.OnSettingsChanged();
			}
		}

		if (statusCancellation is not null)
		{
			statusCancellation.Cancel();
			statusCancellation.Dispose();
		}

		UpdateDanmaku();
		onChanged();
		TryStartRecording();
	}

	public async Task RefreshAsync(CancellationToken cancellationToken = default)
	{
		long danmuVersion = DanmuVersion;
		Apply(await services.RoomApi.GetRoomInfoAsync(RoomId, cancellationToken), danmuVersion);
	}

	// 查询之后弹幕推送过的部分不用应答覆盖：直播状态连同本场信息，标题连同分区
	public void Apply(LiveRoomInfo info, long? danmuVersion = null)
	{
		lock (_lock)
		{
			_room.ApplyInfo(info, danmuVersion);
		}

		SetTitle(info.Title, danmuVersion);
		SetLiveStatus(info.LiveStatus, danmuVersion);
		onChanged();
	}

	public async ValueTask DisposeAsync()
	{
		Task danmu;
		Task status;
		Task recording;

		lock (_lock)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			danmu = _danmuTask;
			status = _statusTask;
			recording = _recordingTask;
		}

		await _lifetime.CancelAsync();

		try
		{
			await Task.WhenAll(danmu, status, recording);
		}
		finally
		{
			UpdateDanmaku();
			await Danmaku.DisposeAsync();

			lock (_lock)
			{
				_statusCancellation?.Dispose();
				_statusCancellation = null;
			}

			_lifetime.Dispose();
		}
	}

	void IRecordingObserver.OnRecordingStarted(string path, RecordingStream stream, IRecordingTimeline timeline, Task closed)
	{
		lock (_lock)
		{
			_recordingPath = path;
			_recordingClosed = closed;
			_activeRecording = new ActiveRecordingDto(stream.Format, stream.Codec, stream.Quality, stream.Restriction, stream.QualityNames, services.TimeProvider.GetUtcNow());
			_activity.OnRecordingStarted();
			Danmaku.OnVideoStarted(timeline, path, CreateDanmakuRun());
		}

		onChanged();
	}

	// 路径已经被录制循环取走时，这一段已经交给了后处理
	void IRecordingObserver.OnSegmentCompleted(string path)
	{
		lock (_lock)
		{
			if (_recordingPath != path)
			{
				return;
			}

			_recordingPath = null;
		}

		// 在录制任务里同步登记，会话释放时等录制任务结束就不会漏掉这一段的后处理
		services.PostProcessor.TrackSegment(path, Task.CompletedTask, Danmaku.CompleteSegment(path), GetSegmentContextAsync, _logger);
	}

	// 分段只换文件，录制时长接着这次连接算
	void IRecordingObserver.OnSegmentStarted(string path)
	{
		lock (_lock)
		{
			_recordingPath = path;
			Danmaku.OnSegmentStarted(path);
		}
	}

	void IRecordingObserver.OnSpeedChanged(double bytesPerSecond)
	{
		lock (_lock)
		{
			_bytesPerSecond = bytesPerSecond;
		}

		onChanged();
	}

	// 在锁内调用；返回被替换的取消源，由调用方到锁外取消，免得循环在持锁的线程上收尾
	private CancellationTokenSource? RestartStatusPolling()
	{
		if (_disposed)
		{
			return null;
		}

		CancellationTokenSource? previous = _statusCancellation;
		_statusCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
		_statusTask = Task.WhenAll(_statusTask, RunStatusPollingAsync(_settings.StatusCheckInterval, _statusCancellation.Token));
		return previous;
	}

	private async Task RunDanmuLoopAsync(CancellationToken cancellationToken)
	{
		// 调用方可能在 UI 线程上，Task.Yield 会把循环投回它的同步上下文
		await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
		using IDisposable? scope = _logger.BeginRoomScope(RoomId);
		ReconnectBackoff backoff = new(() => Settings.DanmuReconnectDelay, services.TimeProvider, services.Random);

		while (!cancellationToken.IsCancellationRequested)
		{
			TimeSpan delay;
			backoff.OnConnecting();
			Danmaku.OnConnecting();

			try
			{
				await foreach (DanmakuMessage message in services.DanmakuSource.ReceiveAsync(RoomId, Danmaku.Options, cancellationToken))
				{
					// 认证后马上就有连接成功和未登录通知，算作收到会让认证后立刻断开的连接一直不退避
					// 原始消息只是存档副本，存不存它都不应影响退避
					if (message is not (DanmakuMessage.Connected or DanmakuMessage.LoginNotice or DanmakuMessage.Raw))
					{
						backoff.OnReceived();
					}

					Danmaku.OnReceived(message);
					Handle(message);
				}

				if (cancellationToken.IsCancellationRequested)
				{
					return;
				}

				delay = backoff.NextDelay();
				LogDanmuDisconnected(_logger, delay);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				delay = backoff.NextDelay();
				LogDanmuFailed(_logger, exception, delay);
			}

			Danmaku.OnDisconnected();

			await Task.Delay(delay, services.TimeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
		}
	}

	private async Task RunStatusPollingAsync(TimeSpan interval, CancellationToken cancellationToken)
	{
		await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
		using IDisposable? scope = _logger.BeginRoomScope(RoomId);
		using PeriodicTimer timer = new(interval, services.TimeProvider);

		try
		{
			do
			{
				await TryRefreshAsync(cancellationToken);
			}
			while (await timer.WaitForNextTickAsync(cancellationToken));
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
	}

	internal void Handle(DanmakuMessage message)
	{
		// 标题分段会立刻用分区写新文件的文件头，先更新分区
		if (message is DanmakuMessage.RoomChanged changed)
		{
			lock (_lock)
			{
				_room.OnRoomChangedPushed(changed);
			}

			SetTitle(changed.Title);
		}

		if (LiveRoomState.PushedStatusOf(message) is { } status)
		{
			lock (_lock)
			{
				_room.OnLiveStatusPushed(status);
			}

			SetLiveStatus(status);
		}
	}

	private void SetTitle(string title, long? danmuVersion = null)
	{
		bool notify;
		SplitControl? split;

		lock (_lock)
		{
			if (_room.ChangeTitle(title, danmuVersion) is not { } change)
			{
				return;
			}

			notify = RoomActivity.ShouldNotifyTitleChange(change, _settings);
			split = _activity.ShouldSplitOnTitleChange(change) ? _split : null;

			// 和分段、开始仅弹幕的工作在同一把锁里排队，标题记录不会排到它们前面
			if (!change.IsInitial)
			{
				Danmaku.OnTitleChanged(title);
			}
		}

		LogTitleChanged(_logger, title);
		onChanged();

		// 是否按标题分段由切分时的设置决定
		split?.RequestTitleSplit();

		if (notify)
		{
			_ = NotifyTitleChangedAsync(title);
		}
	}

	private async Task NotifyTitleChangedAsync(string title)
	{
		if ((await services.ConfigManager.GetAsync()).NotifyOnTitleChange)
		{
			_notifier.ShowTitleChanged(StreamerName, title);
		}
	}

	private void SetLiveStatus(LiveStatus status, long? danmuVersion = null)
	{
		string? title;
		bool notify;

		lock (_lock)
		{
			if (!_room.ChangeLiveStatus(status, danmuVersion))
			{
				return;
			}

			title = _room.Title;
			notify = _settings.IsNotificationEnabled;
		}

		LogLiveStatusChanged(_logger, status);
		UpdateDanmaku();
		onChanged();

		if (status is not LiveStatus.Live)
		{
			return;
		}

		if (notify)
		{
			_notifier.ShowLiveStarted(StreamerName, title);
		}

		TryStartRecording();
	}

	private void TryStartRecording()
	{
		lock (_lock)
		{
			if (_disposed || !_activity.TryStartLoop(_settings, _room.LiveStatus))
			{
				return;
			}

			_recordingCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
			_recordingTask = new RoomRecordingLoop(this, services, Danmaku, _notifier, _logger).RunAsync(_recordingCancellation.Token);
		}

		UpdateDanmaku();
	}

	private void UpdateDanmaku()
	{
		lock (_lock)
		{
			TextOnlyChange change = _activity.UpdateTextOnly(_settings, _room.LiveStatus, _disposed);

			if (change is TextOnlyChange.Started)
			{
				Danmaku.StartTextOnly(CreateDanmakuRun());
			}
			else if (change is TextOnlyChange.Stopped)
			{
				Danmaku.StopTextOnly();
				Danmaku.EndSession();
			}

			Danmaku.SetRecording(_activity.IsRecordingDanmaku(_settings, _disposed));
		}
	}

	private DanmakuRun CreateDanmakuRun()
	{
		return new DanmakuRun(CreateDanmakuHeader, GetDanmakuSettingsAsync);
	}

	private DanmakuFileHeader CreateDanmakuHeader()
	{
		lock (_lock)
		{
			return _room.CreateDanmakuHeader();
		}
	}

	private async ValueTask<DanmakuRunSettings> GetDanmakuSettingsAsync(CancellationToken cancellationToken)
	{
		AppConfig config = await services.ConfigManager.GetAsync(cancellationToken);
		RoomConfig room = Settings;
		return new DanmakuRunSettings(DanmakuProfile.Create(config, room), config.RecordDirectory, config.IncludeTitleInFileName, RecordingSplitPolicy.Create(config, room).OnTitleChange);
	}

	bool IRecordingLoopHost.ShouldKeepRecording(CancellationToken cancellationToken)
	{
		lock (_lock)
		{
			return !cancellationToken.IsCancellationRequested && RoomActivity.ShouldKeepRecording(_settings, _room.LiveStatus);
		}
	}

	void IRecordingLoopHost.OnRecordingLoopEnded()
	{
		lock (_lock)
		{
			_activity.OnLoopEnded();
			_activeRecording = null;
			_bytesPerSecond = 0;
			_recordingCancellation?.Dispose();
			_recordingCancellation = null;
			Danmaku.EndSession();
		}

		UpdateDanmaku();
		onChanged();

		// 循环退出的同时可能又收到了开播消息
		TryStartRecording();
	}

	private async Task<bool> TryRefreshAsync(CancellationToken cancellationToken)
	{
		try
		{
			await RefreshAsync(cancellationToken);
			return true;
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			LogRefreshFailed(_logger, exception);
			return false;
		}
		// 应答已经收到、还在校验时被取消，失败也按取消算；否则状态轮询会以失败结束，房间释放时跳过弹幕收尾
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			throw new OperationCanceledException(null, exception, cancellationToken);
		}
	}

	Task<bool> IRecordingLoopHost.TryRefreshAsync(CancellationToken cancellationToken)
	{
		return TryRefreshAsync(cancellationToken);
	}

	void IRecordingLoopHost.SetConnecting()
	{
		lock (_lock)
		{
			_activity.OnConnecting();
			_activeRecording = null;
		}

		onChanged();
	}

	void IRecordingLoopHost.SetLastError(RoomProblem? error)
	{
		lock (_lock)
		{
			_lastError = error;
		}

		onChanged();
	}

	void IRecordingLoopHost.SetSplitControl(SplitControl split)
	{
		lock (_lock)
		{
			_split = split;
		}
	}

	private async ValueTask<SegmentContext> GetSegmentContextAsync()
	{
		AppConfig config = await services.ConfigManager.GetAsync();
		RoomConfig room = Settings;
		return new SegmentContext(RecordingProfile.Create(config, room), DanmakuProfile.Create(config, room), () => StreamerName);
	}

	ValueTask<SegmentContext> IRecordingLoopHost.GetSegmentContextAsync()
	{
		return GetSegmentContextAsync();
	}

	(string Path, Task Closed)? IRecordingLoopHost.TakeRecording()
	{
		lock (_lock)
		{
			if (_recordingPath is not { } path)
			{
				return null;
			}

			_recordingPath = null;
			return (path, _recordingClosed);
		}
	}

	[LoggerMessage(Level = LogLevel.Information, Message = "Danmu connection closed, reconnecting in {Delay}")]
	private static partial void LogDanmuDisconnected(ILogger logger, TimeSpan delay);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Danmu connection failed, reconnecting in {Delay}")]
	private static partial void LogDanmuFailed(ILogger logger, Exception exception, TimeSpan delay);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to refresh room status")]
	private static partial void LogRefreshFailed(ILogger logger, Exception exception);

	[LoggerMessage(Level = LogLevel.Information, Message = "Title: {Title}")]
	private static partial void LogTitleChanged(ILogger logger, string title);

	[LoggerMessage(Level = LogLevel.Information, Message = "Live status: {Status}")]
	private static partial void LogLiveStatusChanged(ILogger logger, LiveStatus status);
}
