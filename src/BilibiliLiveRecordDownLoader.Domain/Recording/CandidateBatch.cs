namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// QualityNames 是接口和主播放列表给这个直播间各画质起的名称
public sealed record CandidateBatch(IReadOnlyList<StreamCandidate> Candidates, IReadOnlyDictionary<long, string> QualityNames, CandidateRequest Request)
{
	public static CandidateBatch Create(StreamListing listing, IReadOnlyList<StreamCandidate.Variant> variants, RecordingProfile profile, CandidateRequest request)
	{
		IReadOnlyList<StreamCandidate.Listed> listed = CandidateOrder.Sort(listing.Candidates, profile);

		if (variants is [])
		{
			return new CandidateBatch(listed, listing.QualityNames, request);
		}

		Dictionary<long, string> qualityNames = new(listing.QualityNames);

		foreach (StreamCandidate.Variant variant in variants)
		{
			if (variant.QualityName is { } name)
			{
				qualityNames.TryAdd(variant.Qn, name);
			}
		}

		// 直播间列表按合并后的名称显示画质，变体的错误提示也用它，两边叫法才一致
		// 选出的变体可能比接口给的流高、低或同一画质，要合起来一起排
		StreamCandidate[] candidates = [.. listed, .. variants.Select(variant => variant with { QualityName = qualityNames.GetValueOrDefault(variant.Qn) })];
		return new CandidateBatch(CandidateOrder.Sort(candidates, profile), qualityNames, request);
	}
}

// 影响这批候选流的设置都要放进来，变了才会重新请求
public sealed record CandidateRequest(bool HasCookie, StreamQuality Quality, IReadOnlyList<StreamCodec> CodecPriority, IReadOnlyList<StreamFormat> FormatPriority)
{
	public static CandidateRequest Create(RecordingProfile profile, bool hasCookie)
	{
		return new CandidateRequest(hasCookie, profile.Quality, profile.CodecPriority, profile.FormatPriority);
	}

	// 优先级列表每次尝试都重建，要比较内容
	public bool Equals(CandidateRequest? other)
	{
		return other is not null
			&& (HasCookie, Quality) == (other.HasCookie, other.Quality)
			&& CodecPriority.SequenceEqual(other.CodecPriority)
			&& FormatPriority.SequenceEqual(other.FormatPriority);
	}

	public override int GetHashCode()
	{
		return HashCode.Combine(HasCookie, Quality);
	}
}
