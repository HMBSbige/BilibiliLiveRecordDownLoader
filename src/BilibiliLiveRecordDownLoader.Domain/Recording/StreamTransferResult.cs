namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// ActiveDuration 从开始录制算到最后一次收到数据
public sealed record StreamTransferResult(RecordingEnd End, TimeSpan ActiveDuration);
