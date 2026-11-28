using BilibiliLiveRecordDownLoader.Domain.Danmaku;

namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>
/// 房间信息和直播状态，由查询应答和弹幕推送共同更新
/// 自身不加锁：调用方在自己的锁里调用，版本的比较和写入才不会被别的线程隔开
/// </summary>
public sealed class LiveRoomState(long roomId)
{
	private string _area = string.Empty;
	private string _parentArea = string.Empty;
	private string _liveId = string.Empty;
	private DateTimeOffset? _liveStartTime;
	// 弹幕最后一次推送直播状态、标题时的版本：比查询前取得的版本新时，应答里的对应部分已经过时
	private long _liveStatusVersion;
	private long _titleVersion;

	public long RoomId { get; } = roomId;

	public long ShortId { get; private set; }

	public string? UserName { get; private set; }

	public string? Title { get; private set; }

	public LiveStatus LiveStatus { get; private set; } = LiveStatus.Unknown;

	// 查询房间信息之前取得，和应答一起交回
	public long DanmuVersion { get; private set; }

	public string StreamerName => string.IsNullOrEmpty(UserName) ? RoomId.ToString(CultureInfo.InvariantCulture) : UserName;

	public static LiveStatus? PushedStatusOf(DanmakuMessage message)
	{
		return message switch
		{
			DanmakuMessage.LiveStarted => LiveStatus.Live,
			DanmakuMessage.LiveStopped { IsRound: true } => LiveStatus.Round,
			DanmakuMessage.LiveStopped => LiveStatus.Idle,
			DanmakuMessage.RoomChanged or DanmakuMessage.Connected or DanmakuMessage.LoginNotice or DanmakuMessage.Comment or DanmakuMessage.SuperChat or DanmakuMessage.SuperChatDeleted or DanmakuMessage.Gift or DanmakuMessage.GuardBought or DanmakuMessage.Raw => null
		};
	}

	// 查询之后弹幕推送过的部分不用应答覆盖：本场信息跟着直播状态，分区跟着标题
	// 标题和直播状态的变化各有后续处理，由 ChangeTitle、ChangeLiveStatus 分别更新
	public void ApplyInfo(LiveRoomInfo info, long? danmuVersion)
	{
		ShortId = info.ShortId;
		UserName = info.UserName;

		if (IsCurrent(_titleVersion, danmuVersion))
		{
			_area = info.AreaName;
			_parentArea = info.ParentAreaName;
		}

		if (IsCurrent(_liveStatusVersion, danmuVersion))
		{
			_liveId = info.LiveId;
			_liveStartTime = info.LiveStartTime;
		}
	}

	// 标题没变，或者应答里的标题已经被弹幕推送取代时返回 null
	public TitleChange? ChangeTitle(string title, long? danmuVersion)
	{
		if (Title == title || !IsCurrent(_titleVersion, danmuVersion))
		{
			return null;
		}

		TitleChange change = new(Title, title);
		Title = title;
		return change;
	}

	public bool ChangeLiveStatus(LiveStatus status, long? danmuVersion)
	{
		if (LiveStatus == status || !IsCurrent(_liveStatusVersion, danmuVersion))
		{
			return false;
		}

		LiveStatus = status;
		return true;
	}

	// 推送的标题之后由 ChangeTitle 更新
	public void OnRoomChangedPushed(DanmakuMessage.RoomChanged changed)
	{
		_titleVersion = ++DanmuVersion;
		_area = changed.AreaName ?? _area;
		_parentArea = changed.ParentAreaName ?? _parentArea;
	}

	// 推送的直播状态之后由 ChangeLiveStatus 更新
	public void OnLiveStatusPushed(LiveStatus status)
	{
		_liveStatusVersion = ++DanmuVersion;

		// 开播消息不带本场的 live_id 和开播时间，留着的是上一场的值
		if (status is LiveStatus.Live && LiveStatus is not LiveStatus.Live)
		{
			_liveId = string.Empty;
			_liveStartTime = null;
		}
	}

	public DanmakuFileHeader CreateDanmakuHeader()
	{
		return new DanmakuFileHeader
		{
			RoomId = RoomId,
			ShortId = ShortId,
			Streamer = UserName ?? string.Empty,
			Title = Title ?? string.Empty,
			Area = _area,
			ParentArea = _parentArea,
			LiveId = _liveId,
			LiveStartTime = _liveStartTime
		};
	}

	// 和写入在同一次调用里比较，应答更新房间信息之后才到的弹幕消息也能让旧应答作废
	private static bool IsCurrent(long pushedVersion, long? danmuVersion)
	{
		return danmuVersion is not { } version || pushedVersion <= version;
	}
}
