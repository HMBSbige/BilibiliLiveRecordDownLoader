using BilibiliLiveRecordDownLoader.Application.Danmaku;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Danmaku;

// 这些文字写进字幕和录像文件，内容要和写入时的界面语言对应且一字不差
[NotInParallel]
public sealed class DanmakuFileTextsTest
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	[Test]
	public async Task EnglishTextsAreWrittenAsBeforeAsync()
	{
		using AppLanguageScope language = new(English, English);

		using (Assert.Multiple())
		{
			await Assert.That(DanmakuTexts.SubtitleLabels.Gift("用户", "辣条", 1000)).IsEqualTo("用户 sent 辣条 ×1000");
			await Assert.That(DanmakuTexts.SubtitleLabels.Guard("用户", GuardLevel.Admiral, 1000, true)).IsEqualTo("用户 renewed Admiral for 1000 months");
			await Assert.That(DanmakuTexts.ChapterNames.TitleChange("新标题")).IsEqualTo("Title: 新标题");
			await Assert.That(DanmakuTexts.ChapterNames.Highlight("哈哈")).IsEqualTo("Highlight: 哈哈");
			await Assert.That(DanmakuTexts.ChapterNames.Highlight("")).IsEqualTo("Highlight");
		}
	}

	[Test]
	public async Task ChineseTextsAreWrittenAsBeforeAsync()
	{
		using AppLanguageScope language = new(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(DanmakuTexts.SubtitleLabels.Gift("用户", "辣条", 1000)).IsEqualTo("用户 投喂 辣条 ×1000");
			await Assert.That(DanmakuTexts.SubtitleLabels.Guard("用户", GuardLevel.Captain, 1, false)).IsEqualTo("用户 开通了舰长");
			await Assert.That(DanmakuTexts.ChapterNames.TitleChange("新标题")).IsEqualTo("标题：新标题");
			await Assert.That(DanmakuTexts.ChapterNames.Highlight("哈哈")).IsEqualTo("高能：哈哈");
			await Assert.That(DanmakuTexts.ChapterNames.Highlight("")).IsEqualTo("高能");
		}
	}
}
