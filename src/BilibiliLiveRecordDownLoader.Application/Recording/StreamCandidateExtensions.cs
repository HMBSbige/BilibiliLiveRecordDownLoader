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

		public string DisplayName => candidate switch
		{
			StreamCandidate.Listed => candidate.Name,
			StreamCandidate.Variant variant => AppLanguage.Current.RecordingVariantStream.ToString(variant.Format, variant.Codec, new StreamQuality(variant.Qn).GetDisplayName(variant.QualityName))
		};

		public string Provider => candidate switch
		{
			StreamCandidate.Listed => "getRoomPlayInfo",
			StreamCandidate.Variant => "the master playlist"
		};
	}
}
