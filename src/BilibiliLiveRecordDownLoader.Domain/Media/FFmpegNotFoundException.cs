using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Domain.Media;

public sealed class FFmpegNotFoundException() : Exception(new FFmpegFailure.NotFound().DisplayText);
