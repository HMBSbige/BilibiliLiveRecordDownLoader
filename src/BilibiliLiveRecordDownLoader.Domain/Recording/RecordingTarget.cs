namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// ReserveNextPath 按分段开始的时刻预留下一段的路径；IdleTimeout 是设置的值，流本身的静默间隔更长时以流为准
public sealed record RecordingTarget(string FirstPath, Func<DateTimeOffset, string> ReserveNextPath, TimeSpan IdleTimeout);
