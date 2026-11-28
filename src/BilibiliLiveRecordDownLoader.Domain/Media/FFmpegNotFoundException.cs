namespace BilibiliLiveRecordDownLoader.Domain.Media;

/// <summary>按设置里的路径找不到 FFmpeg；消息是给用户看的本地化提示</summary>
public sealed class FFmpegNotFoundException(string message) : Exception(message);
