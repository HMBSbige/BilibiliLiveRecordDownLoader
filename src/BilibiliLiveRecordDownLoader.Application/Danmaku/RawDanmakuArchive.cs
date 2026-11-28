namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 一次录制会话的原始消息文件，开着时才解析原始消息；关了录弹幕再打开时接着写同一个文件
/// 只由房间的弹幕写入者调用，不加锁
/// </summary>
internal sealed partial class RawDanmakuArchive(IDanmakuFileStore files, DanmakuReceiveOptions options, ILogger logger)
{
	private IRawDanmakuWriter? _raw;
	private string? _rawStem;

	private bool _rawAwaitsConnection;

	public bool IsOpen => _raw is not null;

	public TimeSpan? FlushDueIn => _raw?.FlushDueIn;

	// 会话里第一次打开时定下主干，之后都写这一个文件
	public async Task OpenAsync(string stem, bool isEnabled, DanmakuFileConnection connection)
	{
		if (!isEnabled)
		{
			await CloseAsync(true);
			return;
		}

		if (_raw is null)
		{
			string path = (_rawStem ??= stem) + RecordingFileLayout.RawDanmakuExtension;

			try
			{
				_raw = files.OpenRaw(path);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				LogOpenFailed(logger, exception, path);
			}

			_rawAwaitsConnection = _raw is not null && (connection.PendingConnection is not null || connection.Connection is not null);
		}

		options.IncludeRaw = _raw is not null;
	}

	// 这次会话还没打开过时不打开
	public async Task ReopenAsync(bool isEnabled, DanmakuFileConnection connection)
	{
		if (_rawStem is { } stem)
		{
			await OpenAsync(stem, isEnabled, connection);
		}
	}

	public async Task CloseAsync()
	{
		await CloseAsync(true);
	}

	public async Task EndSessionAsync()
	{
		await CloseAsync(true);
		_rawStem = null;
	}

	public async Task WriteAsync(DanmakuMessage.Raw raw, CancellationToken cancellationToken)
	{
		if (_raw is not null)
		{
			await GuardAsync(_raw.WriteAsync(raw.ReceivedAt.UtcTime, raw.Command, raw.Json.Span, cancellationToken));
		}
	}

	// 收到认证就记下，还不知道是否打码
	public async Task WriteConnectedAsync(DanmakuMessage.Connected connected, CancellationToken cancellationToken)
	{
		if (_raw is not null)
		{
			_rawAwaitsConnection = false;
			await GuardAsync(_raw.WriteConnectedAsync(connected.ReceivedAt.UtcTime, connected.IsAnonymous, null, cancellationToken));
		}
	}

	public async Task WriteDisconnectedAsync(DateTimeOffset time, CancellationToken cancellationToken)
	{
		if (_raw is not null)
		{
			await GuardAsync(_raw.WriteDisconnectedAsync(time, cancellationToken));
		}
	}

	// 打开时连着或正在连的文件，连接确定之后补一条连接记录
	public async Task WriteConnectionAsync(DanmakuFileConnection connection, CancellationToken cancellationToken)
	{
		if (!_rawAwaitsConnection || connection.PendingConnection is not null || connection.Connection is not { } connected)
		{
			return;
		}

		_rawAwaitsConnection = false;

		if (_raw is not null)
		{
			await GuardAsync(_raw.WriteConnectedAsync(connected.ReceivedAt.UtcTime, connected.IsAnonymous, connection.IsMasked, cancellationToken));
		}
	}

	// wasOpen 是放置连接记录之前是否开着
	public async Task OnConnectionConfirmedAsync(bool wasOpen, DanmakuFileConnection connection, CancellationToken cancellationToken)
	{
		// 放置时才打开的原始消息文件打开时还不算连着
		_rawAwaitsConnection |= !wasOpen && _raw is not null;
		await WriteConnectionAsync(connection, cancellationToken);
	}

	// 录制结束时连接还在等未登录通知，按没打码补记
	public async Task WriteAwaitedConnectionAsync(DanmakuMessage.Connected connected)
	{
		if (_rawAwaitsConnection && _raw is not null)
		{
			_rawAwaitsConnection = false;
			await GuardAsync(_raw.WriteConnectedAsync(connected.ReceivedAt.UtcTime, connected.IsAnonymous, false, CancellationToken.None));
		}
	}

	public async Task FlushIfDueAsync(CancellationToken cancellationToken)
	{
		if (_raw is not null)
		{
			await GuardAsync(_raw.FlushIfDueAsync(cancellationToken));
		}
	}

	private async Task CloseAsync(bool logFailure)
	{
		options.IncludeRaw = false;
		_rawAwaitsConnection = false;

		if (_raw is not { } raw)
		{
			return;
		}

		_raw = null;

		try
		{
			await raw.DisposeAsync();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			if (logFailure)
			{
				LogRawWriteFailed(logger, exception);
			}
		}
	}

	private async Task GuardAsync(ValueTask write)
	{
		try
		{
			await write;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogRawWriteFailed(logger, exception);
			await CloseAsync(false);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create {Path}")]
	private static partial void LogOpenFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write raw danmaku, they are no longer saved until the next file")]
	private static partial void LogRawWriteFailed(ILogger logger, Exception exception);
}
