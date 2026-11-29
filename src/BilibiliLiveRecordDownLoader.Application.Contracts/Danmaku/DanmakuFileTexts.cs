using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;

// 写进字幕和录像文件的文字：文件内容在写入时按当时的语言定下，之后切换语言也不变
public static class DanmakuFileTexts
{
	public static string Guard(string user, GuardLevel level, int months, bool isRenewal)
	{
		return $"{user} {DanmakuGuardText.Format(level, months, isRenewal)}";
	}

	public static string Gift(string user, string gift, int count)
	{
		return $"{user} {AppLanguage.Current.DanmakuGiftText.ToString(gift, count.ToString(AppLanguage.FormatCulture))}";
	}

	public static string ChapterTitleChange(string title)
	{
		return AppLanguage.Current.ChapterTitleChange.ToString(title);
	}

	public static string ChapterHighlight(string phrase)
	{
		return phrase.Length is 0 ? AppLanguage.Current.ChapterHighlightWithoutPhrase : AppLanguage.Current.ChapterHighlight.ToString(phrase);
	}
}
