namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class CandidateBatchTest
{
	private static readonly CandidateRequest Request = new(false, StreamQuality.Original, [], []);

	private static StreamCandidate.Listed Listed(StreamCodec codec, long qn)
	{
		return new StreamCandidate.Listed(StreamProtocol.HttpHls, StreamFormat.Fmp4, codec, qn, [], [new Uri($"https://cdn.test/live-bvc/1/live_a_b_c_{codec}_{qn}/index.m3u8")]);
	}

	private static StreamCandidate.Variant Variant(StreamCodec codec, long qn, string? qualityName)
	{
		return new StreamCandidate.Variant(codec, qn, qualityName, [new Uri($"https://cdn.test/live-bvc/1/{codec}_{qn}/index.m3u8")]);
	}

	private static RecordingProfile Profile()
	{
		return RecordingProfile.Create(AppConfig.CreateDefault(), new RoomConfig { RoomId = 1, Quality = StreamQuality.Original, CodecPriority = [StreamCodec.Avc, StreamCodec.Hevc] });
	}

	private static string Describe(CandidateBatch batch)
	{
		return string.Join(' ', batch.Candidates.Select(static candidate => candidate switch
		{
			StreamCandidate.Listed listed => $"api:{listed.Codec}@{listed.Qn}",
			StreamCandidate.Variant variant => $"{variant.Codec}@{variant.Qn}:{variant.QualityName}"
		}));
	}

	[Test]
	public async Task ListedStreamsAloneAreSortedWithTheirOwnNamesAsync()
	{
		Dictionary<long, string> names = new() { [10000] = "原画", [250] = "超清" };
		StreamListing listing = new([Listed(StreamCodec.Avc, 250), Listed(StreamCodec.Hevc, 10000)], names);

		CandidateBatch batch = CandidateBatch.Create(listing, [], Profile(), Request);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(batch)).IsEqualTo("api:Hevc@10000 api:Avc@250");
			await Assert.That(batch.QualityNames).IsEquivalentTo(names);
		}
	}

	// 接口给的名称优先，主播放列表只补接口没有的档位；没有名称的变体也用合并后的名称
	[Test]
	public async Task VariantsTakeTheMergedQualityNamesAndAreSortedWithTheListedStreamsAsync()
	{
		StreamListing listing = new([Listed(StreamCodec.Avc, 250), Listed(StreamCodec.Hevc, 250)], new Dictionary<long, string> { [10000] = "原画", [250] = "超清" });
		StreamCandidate.Variant[] variants = [Variant(StreamCodec.Hevc, 10000, "原画 HDR"), Variant(StreamCodec.Avc, 10000, null), Variant(StreamCodec.Avc, 400, "蓝光")];

		CandidateBatch batch = CandidateBatch.Create(listing, variants, Profile(), Request);

		using (Assert.Multiple())
		{
			await Assert.That(Describe(batch)).IsEqualTo("Avc@10000:原画 Hevc@10000:原画 Avc@400:蓝光 api:Avc@250 api:Hevc@250");
			await Assert.That(batch.QualityNames).IsEquivalentTo(new Dictionary<long, string> { [10000] = "原画", [400] = "蓝光", [250] = "超清" });
		}
	}
}
