namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// 平台拒绝请求时抛 LivePlatformException，请求超时抛 TimeoutException，请求没有送达或应答无法解析时抛 LivePlatformUnavailableException
public interface IStreamCandidateApi
{
	Task<StreamListing> GetStreamCandidatesAsync(long roomId, long qn, CancellationToken cancellationToken);

	/// <param name="qn">主播放列表按请求的画质给出不同的变体</param>
	Task<IReadOnlyList<StreamCandidate.Variant>> GetMasterPlaylistVariantsAsync(long roomId, long qn, CancellationToken cancellationToken);
}
