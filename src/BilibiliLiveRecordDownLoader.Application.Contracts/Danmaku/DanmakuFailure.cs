using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;

public closed record DanmakuFailure : ILocalizedFailure
{
	public sealed record FileNotFound(string Path) : DanmakuFailure;

	public sealed record InvalidFile(string Path) : DanmakuFailure;

	// 文件正在录制
	public sealed record FileInUse(string Path) : DanmakuFailure;

	// 不是本程序写的文件
	public sealed record NotRewritable : DanmakuFailure;

	// FileName 是弹幕文件的文件名
	public sealed record VideoNotFound(string FileName) : DanmakuFailure;

	// Message 是系统给出的异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : DanmakuFailure;

	public string DisplayText => this switch
	{
		FileNotFound notFound => AppLanguage.Current.FileNotFound.ToString(notFound.Path),
		InvalidFile invalid => AppLanguage.Current.InvalidDanmakuFile.ToString(invalid.Path),
		FileInUse inUse => AppLanguage.Current.DanmakuFileInUse.ToString(inUse.Path),
		NotRewritable => AppLanguage.Current.DanmakuFileNotRewritable,
		VideoNotFound notFound => AppLanguage.Current.DanmakuVideoNotFound.ToString(notFound.FileName),
		Other other => other.Message
	};
}
