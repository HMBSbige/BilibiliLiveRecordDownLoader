using MediaToolkit.Hybrid;
using MediaChapter = MediaToolkit.MediaChapter;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal sealed class Mp4Converter : IMp4Converter
{
	// 要读遍所有 moof，长录像在机械硬盘上要一会儿，不占用调用方的线程
	public async Task<Mp4ConversionResult> ConvertToMp4InPlaceAsync(string path, IReadOnlyList<RecordingChapter> chapters)
	{
		MediaChapter[] mediaChapters = [.. chapters.Select(static chapter => chapter.ToMedia())];
		HybridConversionResult result = await Task.Run(() => HybridMp4Converter.Convert(path, mediaChapters));
		return result.ToDomain();
	}
}
