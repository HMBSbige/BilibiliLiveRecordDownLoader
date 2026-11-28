using BilibiliLiveRecordDownLoader.Domain.Accounts;

namespace BilibiliLiveRecordDownLoader.Domain.Configuration;

// 配置管理器发布的快照由读取方不加锁地共用，所以不可变，规范化也返回新实例
public sealed record AppConfig
{
	public string? Language { get; init; }

	public AppTheme Theme { get; init; }

	public bool AutoCheckUpdate { get; init; } = true;

	public bool IncludePreRelease { get; init; }

	public double WindowWidth { get; init; } = 1280;

	public double WindowHeight { get; init; } = 720;

	public RoomSortOrder RoomSortOrder { get; init; }

	public string RecordDirectory { get; init; } = string.Empty;

	public string? FFmpegPath { get; init; }

	public string? UserAgent { get; init; }

	public string? Cookie { get; init; }

	// 只有扫码登录才有，续期 Cookie 要用
	public string? RefreshToken { get; init; }

	// 扫码登录或续期时 SESSDATA 的过期时间
	public DateTimeOffset? CookieExpiresAt { get; init; }

	public bool AutoRenewCookie { get; init; } = true;

	public bool UseSystemProxy { get; init; }

	public IReadOnlyList<StreamCodec> CodecPriority { get; init; } = [];

	public IReadOnlyList<StreamFormat> FormatPriority { get; init; } = [];

	public StreamHostSelection StreamHostSelection { get; init; }

	public bool ConvertToMp4 { get; init; }

	public bool DeleteAfterConvert { get; init; }

	public RecordingSplitMode SplitMode { get; init; }

	public TimeSpan SplitDuration { get; init; } = RecordingSplitDefaults.Duration;

	public long SplitSizeMebibytes { get; init; } = RecordingSplitDefaults.SizeMebibytes;

	public bool SplitOnTitleChange { get; init; }

	public bool IncludeTitleInFileName { get; init; } = true;

	public bool NotifyOnRecordingError { get; init; } = true;

	public bool NotifyOnTitleChange { get; init; }

	public bool RemoveFillerData { get; init; }

	public bool RecordSuperChats { get; init; } = true;

	public DanmakuGiftMode GiftMode { get; init; }

	public bool RecordGuards { get; init; } = true;

	// 正数让弹幕更晚出现
	public TimeSpan DanmakuOffset { get; init; }

	public bool GenerateDanmakuSubtitle { get; init; } = true;

	public bool ShowPaidMessagesInSubtitle { get; init; } = true;

	public bool SaveRawDanmaku { get; init; }

	public bool WriteChaptersOnConvert { get; init; }

	public IReadOnlyList<RoomConfig> Rooms { get; init; } = [];

	public static AppConfig CreateDefault()
	{
		return new AppConfig().Normalize();
	}

	public AppConfig Normalize()
	{
		return this with
		{
			Language = ConfigValues.NormalizeText(Language),
			RecordDirectory = ConfigValues.NormalizeRecordDirectory(RecordDirectory),
			FFmpegPath = ConfigValues.NormalizeText(FFmpegPath),
			UserAgent = ConfigValues.NormalizeText(UserAgent),
			Cookie = ConfigValues.NormalizeText(Cookie),
			RefreshToken = ConfigValues.NormalizeText(RefreshToken),
			// 枚举在配置里也能写成数字；按值分支的地方不认识未定义的值
			Theme = DefinedOrDefault(Theme),
			RoomSortOrder = DefinedOrDefault(RoomSortOrder),
			StreamHostSelection = DefinedOrDefault(StreamHostSelection),
			SplitMode = DefinedOrDefault(SplitMode),
			GiftMode = DefinedOrDefault(GiftMode),
			CodecPriority = StreamPriority.Normalize(CodecPriority, StreamPriority.DefaultCodecs),
			FormatPriority = StreamPriority.Normalize(FormatPriority, StreamPriority.DefaultFormats),
			SplitDuration = ConfigValues.ClampSplitDuration(SplitDuration),
			SplitSizeMebibytes = ConfigValues.ClampSplitSize(SplitSizeMebibytes),
			DanmakuOffset = ConfigValues.ClampDanmakuOffset(DanmakuOffset),
			// 手改的配置里 Rooms 或其中的元素可能是 null
			// ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
			Rooms = [.. (Rooms ?? []).Where(static room => room is { RoomId: > 0 }).DistinctBy(static room => room.RoomId).Select(static room => room.Normalize())]
		};
	}

	// 方法而不是属性：不进 JSON，配置文件里仍是三个独立的键
	public LoginSession GetLoginSession()
	{
		return new LoginSession(Cookie, RefreshToken, CookieExpiresAt);
	}

	public AppConfig WithLoginSession(LoginSession session)
	{
		return this with { Cookie = session.Cookie, RefreshToken = session.RefreshToken, CookieExpiresAt = session.ExpiresAt };
	}

	private static T DefinedOrDefault<T>(T value) where T : struct, Enum
	{
		return Enum.IsDefined(value) ? value : default;
	}
}
