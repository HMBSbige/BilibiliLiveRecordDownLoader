namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// 一路打开中接口给的流的失败，全部打不开时据此报错；主播放列表的变体只是试试，不计入
public sealed class CandidateOpenFailures
{
	// FastestResponse 同时打开各个主机，失败回调可能并发
	private readonly Lock _lock = new();
	private CandidateBatch? _batch;
	private (StreamCandidate.Listed Candidate, Uri Endpoint, Exception Exception)? _last;

	// 主播没在推流时 CDN 返回 404
	private bool _isEveryFailureNotFound = true;

	public (StreamCandidate.Listed Candidate, Uri Endpoint, Exception Exception)? Last
	{
		get
		{
			lock (_lock)
			{
				return _last;
			}
		}
	}

	public bool IsStreamerSilent
	{
		get
		{
			lock (_lock)
			{
				return _last is not null && _isEveryFailureNotFound;
			}
		}
	}

	// 每试一路流之前调用；换了一批说明旧签名地址全部打不开，结果只看新的一批：旧地址 403、新地址 404 是主播没在推流
	public void OnTrying(CandidateBatch batch)
	{
		lock (_lock)
		{
			if (ReferenceEquals(batch, _batch))
			{
				return;
			}

			_batch = batch;
			_last = null;
			_isEveryFailureNotFound = true;
		}
	}

	public void OnHostFailed(StreamCandidate.Listed candidate, Uri endpoint, StreamHostFailure failure)
	{
		lock (_lock)
		{
			_last = (candidate, endpoint, failure.Exception);
			_isEveryFailureNotFound &= failure.Kind is StreamHostFailureKind.NotFound;
		}
	}
}
