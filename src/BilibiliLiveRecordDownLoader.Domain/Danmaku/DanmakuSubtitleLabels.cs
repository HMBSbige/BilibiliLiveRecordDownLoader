namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

// 传入的昵称和礼物名已经转义；Guard 的参数是昵称、等级、月数和是否续费，Gift 的参数是昵称、礼物名和数量
public sealed record DanmakuSubtitleLabels(Func<string, GuardLevel, int, bool, string> Guard, Func<string, string, int, string> Gift);
