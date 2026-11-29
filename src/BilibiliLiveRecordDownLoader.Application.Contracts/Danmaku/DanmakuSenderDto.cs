namespace BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;

/// <summary>匿名连接收到打码的消息时 <paramref name="UserId"/> 为 0</summary>
public sealed record DanmakuSenderDto(long UserId, string Name, GuardLevel GuardLevel, DanmakuMedalDto? Medal);

/// <summary><paramref name="Color"/> 是十进制 RGB</summary>
public sealed record DanmakuMedalDto(int Level, string Name, int Color, bool IsLit);
