namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// Segment 从 0 开始；Time 从这个文件的第一帧算起
public readonly record struct TimelinePosition(int Segment, string Path, TimeSpan Time);
