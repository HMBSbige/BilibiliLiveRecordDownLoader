namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 按设置里的路径找 FFmpeg，每次调用时重新读取设置
public interface IFFmpegTools
{
	// 找不到 FFmpeg 或它不能运行时为 null
	Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken);

	// 找不到 FFmpeg 时抛 InvalidOperationException，消息是本地化的提示；弹幕文件页提交剪辑前不检查 FFmpeg，靠这个异常类型把它转成给用户看的失败
	// 返回的实例一直用此刻找到的 FFmpeg，排队期间改了设置也不影响已经接受的任务
	Task<IMediaTranscoder> GetTranscoderAsync(CancellationToken cancellationToken);
}
