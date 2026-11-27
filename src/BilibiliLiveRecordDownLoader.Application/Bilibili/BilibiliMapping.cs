using Bili = BilibiliLive.Enums;
using BiliDanmu = BilibiliLive.Danmu;

namespace BilibiliLiveRecordDownLoader.Application.Bilibili;

// 按名字逐个对应而不强转：两边的数值相同只是约定，强转在一边新增成员时不会报错
internal static class BilibiliMapping
{
	extension(Bili.LiveStatus status)
	{
		public LiveStatus ToDomain()
		{
			return status switch
			{
				Bili.LiveStatus.Unknown => LiveStatus.Unknown,
				Bili.LiveStatus.Idle => LiveStatus.Idle,
				Bili.LiveStatus.Live => LiveStatus.Live,
				Bili.LiveStatus.Round => LiveStatus.Round
			};
		}
	}

	extension(BiliDanmu.GuardLevel level)
	{
		public GuardLevel ToDomain()
		{
			return level switch
			{
				BiliDanmu.GuardLevel.None => GuardLevel.None,
				BiliDanmu.GuardLevel.Governor => GuardLevel.Governor,
				BiliDanmu.GuardLevel.Admiral => GuardLevel.Admiral,
				BiliDanmu.GuardLevel.Captain => GuardLevel.Captain
			};
		}
	}

	extension(StreamHostSelection selection)
	{
		public Bili.StreamHostSelection ToBilibili()
		{
			return selection switch
			{
				StreamHostSelection.FirstResponse => Bili.StreamHostSelection.FirstResponse,
				StreamHostSelection.FastestResponse => Bili.StreamHostSelection.FastestResponse,
				StreamHostSelection.Random => Bili.StreamHostSelection.Random
			};
		}
	}

	extension(LiveStreamListing listing)
	{
		public StreamListing ToDomain()
		{
			return new StreamListing([.. listing.Candidates.Select(static candidate => candidate.ToDomain())], listing.QualityNames);
		}
	}

	extension(LiveStreamCandidate.Listed candidate)
	{
		public StreamCandidate.Listed ToDomain()
		{
			return new StreamCandidate.Listed(candidate.Protocol.ToDomain(), candidate.Format.ToDomain(), candidate.Codec.ToDomain(), candidate.Qn, candidate.AcceptQualities, candidate.Urls) { StreamName = candidate.StreamName };
		}
	}

	extension(LiveStreamCandidate.Variant candidate)
	{
		public StreamCandidate.Variant ToDomain()
		{
			return new StreamCandidate.Variant(candidate.Codec.ToDomain(), candidate.Qn, candidate.QualityName, candidate.Urls) { StreamName = candidate.StreamName };
		}
	}

	extension(StreamCandidate candidate)
	{
		public LiveStreamCandidate ToBilibili()
		{
			return candidate switch
			{
				StreamCandidate.Listed listed => new LiveStreamCandidate.Listed(listed.Protocol.ToBilibili(), listed.Format.ToBilibili(), listed.Codec.ToBilibili(), listed.Qn, listed.AcceptQualities, listed.Urls) { StreamName = listed.StreamName },
				StreamCandidate.Variant variant => new LiveStreamCandidate.Variant(variant.Codec.ToBilibili(), variant.Qn, variant.QualityName, variant.Urls) { StreamName = variant.StreamName }
			};
		}
	}

	extension(Bili.StreamProtocol protocol)
	{
		public StreamProtocol ToDomain()
		{
			return protocol switch
			{
				Bili.StreamProtocol.HttpStream => StreamProtocol.HttpStream,
				Bili.StreamProtocol.HttpHls => StreamProtocol.HttpHls
			};
		}
	}

	extension(StreamProtocol protocol)
	{
		public Bili.StreamProtocol ToBilibili()
		{
			return protocol switch
			{
				StreamProtocol.HttpStream => Bili.StreamProtocol.HttpStream,
				StreamProtocol.HttpHls => Bili.StreamProtocol.HttpHls
			};
		}
	}

	extension(Bili.StreamFormat format)
	{
		public StreamFormat ToDomain()
		{
			return format switch
			{
				Bili.StreamFormat.Flv => StreamFormat.Flv,
				Bili.StreamFormat.Ts => StreamFormat.Ts,
				Bili.StreamFormat.Fmp4 => StreamFormat.Fmp4
			};
		}
	}

	extension(StreamFormat format)
	{
		public Bili.StreamFormat ToBilibili()
		{
			return format switch
			{
				StreamFormat.Flv => Bili.StreamFormat.Flv,
				StreamFormat.Ts => Bili.StreamFormat.Ts,
				StreamFormat.Fmp4 => Bili.StreamFormat.Fmp4
			};
		}
	}

	extension(Bili.StreamCodec codec)
	{
		public StreamCodec ToDomain()
		{
			return codec switch
			{
				Bili.StreamCodec.Avc => StreamCodec.Avc,
				Bili.StreamCodec.Hevc => StreamCodec.Hevc,
				Bili.StreamCodec.Av1 => StreamCodec.Av1
			};
		}
	}

	extension(StreamCodec codec)
	{
		public Bili.StreamCodec ToBilibili()
		{
			return codec switch
			{
				StreamCodec.Avc => Bili.StreamCodec.Avc,
				StreamCodec.Hevc => Bili.StreamCodec.Hevc,
				StreamCodec.Av1 => Bili.StreamCodec.Av1
			};
		}
	}
}
