namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public interface ILiveStreamOpener
{
	// connectTimeout 对每个主机单独计时；每个打开失败的主机调用一次 hostFailed，FastestResponse 时可能并发调用
	// 全部主机都打不开时返回 null
	Task<ILiveStreamConnection?> OpenAsync(StreamCandidate candidate, StreamHostSelection selection, TimeSpan connectTimeout, Action<Uri, StreamHostFailure> hostFailed, CancellationToken cancellationToken);
}
