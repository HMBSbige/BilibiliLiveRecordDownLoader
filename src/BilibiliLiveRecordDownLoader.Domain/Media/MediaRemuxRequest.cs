namespace BilibiliLiveRecordDownLoader.Domain.Media;

// RepairFlv 为 true 时忽略 Chapters；章节写不出来时照样转封装，只是不带章节
public sealed record MediaRemuxRequest(string Source, string Destination, bool RepairFlv, IReadOnlyList<RecordingChapter>? Chapters);
