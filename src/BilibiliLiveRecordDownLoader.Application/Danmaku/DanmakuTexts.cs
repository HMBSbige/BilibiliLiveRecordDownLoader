namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

internal static class DanmakuTexts
{
	public static DanmakuSubtitleLabels SubtitleLabels => new(DanmakuFileTexts.Guard, DanmakuFileTexts.Gift);

	public static DanmakuChapterNames ChapterNames => new(DanmakuFileTexts.ChapterTitleChange, DanmakuFileTexts.ChapterHighlight);
}
