namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class PostProcessPlanTest
{
	private static readonly string Stem = Path.Combine("records", "1", "20260102_030405_标题");

	[Test]
	[Arguments("_fmp4.mp4")]
	public async Task TooShortRecordingIsDiscardedWithTheDanmakuAndSubtitleOfItsStemAsync(string suffix)
	{
		PostProcessPlan plan = PostProcessPlan.Create(Stem + suffix, RecordingRetention.MinimumLength - 1, CreateProfile(), CreateDanmakuProfile(generateSubtitle: true, writeChapters: true));

		PostProcessPlan.Discard? discard = await Assert.That(plan).IsTypeOf<PostProcessPlan.Discard>();
		await Assert.That(discard!.Companions).IsEquivalentTo([Stem + ".xml", Stem + ".ass"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task RecordingOfTheMinimumLengthIsKeptAsync()
	{
		PostProcessPlan plan = PostProcessPlan.Create(Stem + ".flv", RecordingRetention.MinimumLength, CreateProfile(), CreateDanmakuProfile());

		await Assert.That(plan).IsTypeOf<PostProcessPlan.Keep>();
	}

	[Test]
	[Arguments(".flv", false)]
	[Arguments(".ts", true)]
	public async Task FlvAndTsAreRemuxedWhenConversionIsOnAsync(string suffix, bool deleteAfterConvert)
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + suffix, CreateProfile(true, deleteAfterConvert), CreateDanmakuProfile(writeChapters: true));

		using (Assert.Multiple())
		{
			await Assert.That(plan.Conversion).IsEqualTo(new RecordingConversion.Remux(Stem + ".mp4", deleteAfterConvert));
			await Assert.That(plan.WriteChapters).IsTrue();
		}
	}

	[Test]
	public async Task ChaptersAreNotWrittenWithoutAConversionTargetAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + ".flv", CreateProfile(convertToMp4: false), CreateDanmakuProfile(writeChapters: true));

		using (Assert.Multiple())
		{
			await Assert.That(plan.Conversion).IsTypeOf<RecordingConversion.None>();
			await Assert.That(plan.WriteChapters).IsFalse();
			await Assert.That(plan.NeedsDanmaku).IsFalse();
		}
	}

	[Test]
	public async Task ChaptersAreNotWrittenWhenTurnedOffAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + "_fmp4.mp4", CreateProfile(), CreateDanmakuProfile());

		using (Assert.Multiple())
		{
			await Assert.That(plan.WriteChapters).IsFalse();
			await Assert.That(plan.NeedsDanmaku).IsFalse();
		}
	}

	[Test]
	public async Task ChaptersAloneNeedTheDanmakuAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + ".flv", CreateProfile(), CreateDanmakuProfile(writeChapters: true));

		using (Assert.Multiple())
		{
			await Assert.That(plan.SubtitlePath).IsNull();
			await Assert.That(plan.NeedsDanmaku).IsTrue();
		}
	}

	[Test]
	public async Task LiveTitleComesFromTheNativeDanmakuHeaderAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + ".flv", CreateProfile(), CreateDanmakuProfile());

		await Assert.That(plan.GetLiveTitle(new DanmakuFileSource.Native(new DanmakuFileHeader { Title = "直播标题" }))).IsEqualTo("直播标题");
	}

	[Test]
	public async Task LiveTitleFallsBackToTheRecordingNameAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Stem + "_fmp4.mp4", CreateProfile(), CreateDanmakuProfile());

		using (Assert.Multiple())
		{
			await Assert.That(plan.GetLiveTitle(new DanmakuFileSource.Native(new DanmakuFileHeader()))).IsEqualTo("20260102_030405_标题");
			await Assert.That(plan.GetLiveTitle(new DanmakuFileSource.Standard())).IsEqualTo("20260102_030405_标题");
		}
	}

	// 文件名里的直播标题可以带点，点后面的部分不是扩展名
	[Test]
	public async Task LiveTitleFallbackKeepsADotInTheRecordingNameAsync()
	{
		PostProcessPlan.Keep plan = await KeepAsync(Path.Combine("records", "1", "20260102_030405_v1.5") + ".flv", CreateProfile(), CreateDanmakuProfile());

		await Assert.That(plan.GetLiveTitle(new DanmakuFileSource.Standard())).IsEqualTo("20260102_030405_v1.5");
	}

	private static async Task<PostProcessPlan.Keep> KeepAsync(string path, RecordingProfile recording, DanmakuProfile danmaku)
	{
		PostProcessPlan plan = PostProcessPlan.Create(path, RecordingRetention.MinimumLength, recording, danmaku);
		PostProcessPlan.Keep? keep = await Assert.That(plan).IsTypeOf<PostProcessPlan.Keep>();
		return keep!;
	}

	private static RecordingProfile CreateProfile(bool convertToMp4 = true, bool deleteAfterConvert = false)
	{
		AppConfig config = AppConfig.CreateDefault() with
		{
			ConvertToMp4 = convertToMp4,
			DeleteAfterConvert = deleteAfterConvert
		};
		return RecordingProfile.Create(config, new RoomConfig { RoomId = 1 });
	}

	private static DanmakuProfile CreateDanmakuProfile(bool generateSubtitle = false, bool writeChapters = false)
	{
		return new DanmakuProfile(true, true, DanmakuGiftMode.None, true, TimeSpan.Zero, generateSubtitle, true, false, writeChapters);
	}
}
