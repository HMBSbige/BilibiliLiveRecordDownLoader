namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 把本程序录的 fMP4 原地转成普通 MP4，不需要 FFmpeg
public interface IMp4Converter
{
	// 文件被别的程序占着写不了时抛 IOException
	Task<Mp4ConversionResult> ConvertToMp4InPlaceAsync(string path, IReadOnlyList<RecordingChapter> chapters);
}
