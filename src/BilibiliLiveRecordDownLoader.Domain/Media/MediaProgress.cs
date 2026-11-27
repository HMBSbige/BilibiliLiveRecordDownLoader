namespace BilibiliLiveRecordDownLoader.Domain.Media;

public readonly record struct MediaProgress(TimeSpan? Duration, TimeSpan? Position);
