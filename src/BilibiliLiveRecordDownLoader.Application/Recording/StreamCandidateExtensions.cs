namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal static class StreamCandidateExtensions
{
	extension(StreamCandidate candidate)
	{
		public string Name => candidate switch
		{
			StreamCandidate.Listed listed => $"{listed.Format}/{listed.Codec}",
			StreamCandidate.Variant variant => string.Create(CultureInfo.InvariantCulture, $"{variant.Format}/{variant.Codec} {variant.Qn} from the master playlist")
		};

		public string Provider => candidate switch
		{
			StreamCandidate.Listed => "getRoomPlayInfo",
			StreamCandidate.Variant => "the master playlist"
		};

		public StreamCandidateDto ToDto()
		{
			return candidate switch
			{
				StreamCandidate.Listed listed => new StreamCandidateDto.Listed(listed.Format, listed.Codec),
				StreamCandidate.Variant variant => new StreamCandidateDto.Variant(variant.Format, variant.Codec, new StreamQuality(variant.Qn), variant.QualityName)
			};
		}
	}
}
