namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public sealed record RecordingChapter(TimeSpan Start, TimeSpan End, string Title);
