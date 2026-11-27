namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>请求没有送达直播平台，或者应答无法解析；平台明确拒绝时用 <see cref="LivePlatformException"/>，请求超时仍是 <see cref="TimeoutException"/></summary>
public sealed class LivePlatformUnavailableException(string message, Exception innerException) : Exception(message, innerException);
