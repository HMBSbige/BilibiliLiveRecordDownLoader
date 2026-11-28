namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

/// <summary>
/// 弹幕文件里记下的连接状态：认证之后先等未登录通知，确定了这次连接是否打码再写连接记录
/// 只由房间的弹幕写入者调用，不加锁
/// </summary>
public sealed class DanmakuFileConnection(TimeProvider timeProvider)
{
	// 未登录通知紧跟在认证之后，等它再写连接记录，免得一次连接写两条
	public static readonly TimeSpan LoginNoticeWait = TimeSpan.FromSeconds(2);

	private long _pendingSince;

	/// <summary>已经确定的连接，断开后为 null</summary>
	public DanmakuMessage.Connected? Connection { get; private set; }

	public bool IsMasked { get; private set; }

	/// <summary>认证了、还在等未登录通知的连接</summary>
	public DanmakuMessage.Connected? PendingConnection { get; private set; }

	/// <summary>确定了没打码、之后才收到未登录通知时要补记的连接</summary>
	public DanmakuMessage.Connected? UnmaskedConnection => Connection is { } connection && !IsMasked ? connection : null;

	/// <summary>没在等未登录通知时为 null，等够了为 0</summary>
	public TimeSpan? LoginNoticeDueIn
	{
		get
		{
			if (PendingConnection is null)
			{
				return null;
			}

			TimeSpan remaining = LoginNoticeWait - timeProvider.GetElapsedTime(_pendingSince);
			return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
		}
	}

	public bool IsLoginNoticeWaitOver => PendingConnection is not null && timeProvider.GetElapsedTime(_pendingSince) >= LoginNoticeWait;

	public void OnConnected(DanmakuMessage.Connected connected)
	{
		PendingConnection = connected;
		_pendingSince = timeProvider.GetTimestamp();
	}

	// 确定连接分两步：先取出等着的连接，调用方把连接记录放进文件之后再 Confirm；中间新建的文件按确定之前的状态开头，也不算在等连接记录
	public DanmakuMessage.Connected? TakePendingConnection()
	{
		DanmakuMessage.Connected? connected = PendingConnection;
		PendingConnection = null;
		return connected;
	}

	public void Confirm(DanmakuMessage.Connected connected, bool masked)
	{
		Connection = connected;
		IsMasked = masked;
	}

	public void Mask()
	{
		IsMasked = true;
	}

	public void OnDisconnected()
	{
		Connection = null;
		IsMasked = false;
	}

	public FileStart StartOfNewFile()
	{
		if (PendingConnection is not null)
		{
			return new FileStart.AwaitingConnection();
		}

		return Connection is { } connection ? new FileStart.Connected(connection.IsAnonymous, IsMasked) : new FileStart.Disconnected();
	}

	public closed record FileStart
	{
		/// <summary>连接确定之后再写连接记录</summary>
		public sealed record AwaitingConnection : FileStart;

		public sealed record Connected(bool Anonymous, bool Masked) : FileStart;

		/// <summary>从开头就在断线的缺口里</summary>
		public sealed record Disconnected : FileStart;
	}
}
