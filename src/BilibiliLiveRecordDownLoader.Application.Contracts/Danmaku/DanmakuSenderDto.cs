namespace BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;

/// <param name="UserId">匿名连接收到打码的消息时为 0</param>
public sealed record DanmakuSenderDto(long UserId, string Name, GuardLevel GuardLevel, DanmakuMedalDto? Medal);

/// <param name="Color">十进制 RGB</param>
public sealed record DanmakuMedalDto(int Level, string Name, int Color, bool IsLit);
