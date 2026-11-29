using BilibiliLiveRecordDownLoader.Application.Contracts.Danmaku;
using BilibiliLiveRecordDownLoader.Application.Contracts.Media;
using BilibiliLiveRecordDownLoader.Application.Danmaku;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Danmaku;

public sealed class DanmakuAppServiceTest
{
	private static readonly DanmakuHighlightDto Highlight = new(TimeSpan.FromSeconds(3725), TimeSpan.FromSeconds(3730), TimeSpan.FromSeconds(3740), "好耶");

	private static ServiceProvider CreateServices(CutRecorder? cuts = null, AppConfig? config = null, IRoomDanmakuRegistry? rooms = null)
	{
		ServiceCollection services = new();

		// 换掉房间服务给的录制状态，不用真的开始录制
		if (rooms is not null)
		{
			services.AddSingleton(rooms);
		}

		return services
			.AddLogging()
			.AddSingleton<TimeProvider>(new FakeTimeProvider())
			.AddFakeConfig(new FakeConfigManager(config))
			.AddSingleton<INotificationService, RecordingNotifications>()
			.AddSingleton<IMediaToolAppService>(cuts ?? new CutRecorder())
			.AddInfrastructure()
			.AddApplication()
			.BuildServiceProvider();
	}

	private static async Task<string> WriteDanmakuAsync(TestDirectory directory, IEnumerable<DanmakuRecord> records, CancellationToken cancellationToken, string name = "20260102_030405.xml")
	{
		string path = directory.Combine(name);
		await File.WriteAllBytesAsync(path, await DanmakuSamples.WriteAsync(records, cancellationToken), cancellationToken);
		return path;
	}

	private static byte[] Flv(int width, int height)
	{
		return [.. FlvSamples.Header, .. FlvSamples.MetadataWithSize(width, height)];
	}

	[Test]
	public async Task OpeningAFileGivesEntriesDensityHighlightsAndTheVideoAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		DanmakuRecord[] records =
		[
			.. Enumerable.Range(0, 600).Select(static i => DanmakuSamples.Comment(i * 3, $@"日常{i}", i % 4 + 1)),
			.. Enumerable.Range(0, 40).Select(static i => DanmakuSamples.Comment(900 + i * 0.01, i % 2 is 0 ? @"好耶" : $@"不同的话{i}", 1000 + i))
		];
		string path = await WriteDanmakuAsync(directory, records, cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.flv"), [1], cancellationToken);

		DanmakuFileDto file = await services.GetRequiredService<IDanmakuAppService>().OpenFileAsync(path, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(file.Source).IsEqualTo(new DanmakuFileSourceDto.Native("测试主播", "测试标题", TimeSpan.Zero));
			await Assert.That(file.IsComplete).IsTrue();
			await Assert.That(file.Entries).Count().IsEqualTo(640);
			await Assert.That(file.Entries[0]).IsEqualTo(new DanmakuFileEntryDto(TimeSpan.Zero, new DanmakuEntryDto.Comment(new DanmakuSenderDto(1, "观众", GuardLevel.None, null), "日常0", false)));
			await Assert.That(file.Density.BinWidth).IsEqualTo(TimeSpan.FromSeconds(5));
			await Assert.That(file.Density.Counts.Sum()).IsEqualTo(640);
			await Assert.That(file.Density.Counts[180]).IsEqualTo(42);
			await Assert.That(file.Highlights).IsEquivalentTo([new DanmakuHighlightDto(TimeSpan.FromSeconds(900), TimeSpan.FromSeconds(900), TimeSpan.FromSeconds(905), "好耶")]);
			await Assert.That(file.VideoPath).IsEqualTo(directory.Combine("20260102_030405.flv"));
			await Assert.That(file.Entries.Select(static entry => entry.Time)).IsInOrder().Because("文件里 900 秒附近的弹幕写在最后，打开时要按时间排好");
		}
	}

	[Test]
	public async Task OwnFileWithOnlyTheHeaderOpensAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		byte[] content = await DanmakuSamples.WriteAsync([], cancellationToken);
		int headerEnd = content.AsSpan().IndexOf("/>\n"u8) + 3;
		string path = directory.Combine("20260102_030405.xml");
		await File.WriteAllBytesAsync(path, content.AsMemory(0, headerEnd), cancellationToken);

		DanmakuFileDto file = await services.GetRequiredService<IDanmakuAppService>().OpenFileAsync(path, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(file.Source).IsTypeOf<DanmakuFileSourceDto.Native>();
			await Assert.That(file.IsComplete).IsFalse();
			await Assert.That(file.Entries).IsEmpty();
		}
	}

	[Test]
	public async Task DensityBinsWidenInWholeSecondsForLongFilesAsync()
	{
		DanmakuDensityDto density = DanmakuAppService.ComputeDensity([DanmakuSamples.Comment(0), DanmakuSamples.Comment(12 * 3600)]);

		using (Assert.Multiple())
		{
			await Assert.That(density.BinWidth).IsEqualTo(TimeSpan.FromSeconds(22));
			await Assert.That(density.Counts).Count().IsLessThanOrEqualTo(DanmakuAppService.MaxDensityBins);
			await Assert.That((density.Counts[0], density.Counts[^1])).IsEqualTo((1, 1));
		}
	}

	[Test]
	public async Task NonDanmakuFileIsRejectedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = directory.Combine("a.xml");
		await File.WriteAllTextAsync(path, "not xml", cancellationToken);

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().OpenFileAsync(path, cancellationToken)).WithMessage(AppLanguage.Current.InvalidDanmakuFile.ToString(path));

		await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.InvalidFile(path));
	}

	[Test]
	public async Task MissingFileIsReportedWithALocalizedReasonAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = directory.Combine("missing.xml");

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().OpenFileAsync(path, cancellationToken)).WithMessage(AppLanguage.Current.FileNotFound.ToString(path));

		await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.FileNotFound(path));
	}

	[Test]
	public async Task UnreadableFileIsReportedWithTheSystemReasonAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string expected = Assert.Throws<UnauthorizedAccessException>(() => new FileStream(directory.Root, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose()).Message;

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().OpenFileAsync(directory.Root, cancellationToken)).WithMessage(expected);

		await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.Other(expected));
	}

	[Test]
	public async Task FileLockedByAnotherProgramIsReportedWithTheSystemReasonAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		byte[] content = await File.ReadAllBytesAsync(path, cancellationToken);

		using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			string expected = Assert.Throws<IOException>(() => File.ReadAllBytes(path)).Message;

			UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().ChangeOffsetAsync(path, TimeSpan.FromSeconds(5), cancellationToken)).WithMessage(expected);

			await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.Other(expected));
		}

		await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(content, CollectionOrdering.Matching);
	}

	[Test]
	public async Task OffsetOfAFileFromAnotherProgramIsNotChangedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = directory.Combine("a.xml");
		await File.WriteAllTextAsync(path, "<?xml version=\"1.0\" encoding=\"UTF-8\"?><i><d p=\"1,1,25,16777215,0,0,0,0\">弹幕</d></i>", cancellationToken);

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().ChangeOffsetAsync(path, TimeSpan.FromSeconds(5), cancellationToken)).WithMessage(AppLanguage.Current.DanmakuFileNotRewritable);

		await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.NotRewritable());
	}

	[Test]
	public async Task OffsetOfAFileBeingRecordedIsNotChangedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		byte[] content = await File.ReadAllBytesAsync(path, cancellationToken);
		await using ServiceProvider services = CreateServices(rooms: new WritingRooms(path));

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().ChangeOffsetAsync(path, TimeSpan.FromSeconds(5), cancellationToken)).WithMessage(AppLanguage.Current.DanmakuFileInUse.ToString(path));

		using (Assert.Multiple())
		{
			await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.FileInUse(path));
			await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(content, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task UnmonitoredRoomHasNoLiveFeedAsync()
	{
		await using ServiceProvider services = CreateServices();

		await Assert.That(services.GetRequiredService<IDanmakuAppService>().TrySubscribe(1)).IsNull();
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ChangingTheOffsetRewritesTheFileAndRegeneratesTheSubtitleAsync(bool showPaidMessages, CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		AppConfig config = AppConfig.CreateDefault() with { ShowPaidMessagesInSubtitle = showPaidMessages };
		await using ServiceProvider services = CreateServices(config: config);
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10), new DanmakuRecord.SuperChat(TimeSpan.FromSeconds(20), 1, "老板", 30000, TimeSpan.FromSeconds(60), "醒目留言")], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.flv"), Flv(1280, 720), cancellationToken);

		IDanmakuAppService danmaku = services.GetRequiredService<IDanmakuAppService>();
		DanmakuOffsetResult result = await danmaku.ChangeOffsetAsync(path, TimeSpan.FromSeconds(2), cancellationToken);
		DanmakuFileDto file = await danmaku.OpenFileAsync(path, cancellationToken);
		string subtitle = await File.ReadAllTextAsync(directory.Combine("20260102_030405.ass"), cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(new DanmakuOffsetResult.Updated(directory.Combine("20260102_030405.ass")));
			await Assert.That(file.Source).IsEqualTo(new DanmakuFileSourceDto.Native("测试主播", "测试标题", TimeSpan.FromSeconds(2)));
			await Assert.That(file.Entries.Select(static entry => entry.Time)).IsEquivalentTo([TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(22)], CollectionOrdering.Matching);
			await Assert.That(subtitle).Contains("PlayResX: 1280");
			await Assert.That(subtitle.Contains("}醒目留言", StringComparison.Ordinal)).IsEqualTo(showPaidMessages);
		}
	}

	[Test]
	public async Task SubtitleOpenElsewhereIsReportedAfterTheFileIsRewrittenAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405_fmp4.mp4"), Fmp4Samples.TimedInit(1000, 1920, 1080), cancellationToken);
		string subtitle = directory.Combine("20260102_030405.ass");
		await File.WriteAllTextAsync(subtitle, "old", cancellationToken);
		IDanmakuAppService danmaku = services.GetRequiredService<IDanmakuAppService>();
		DanmakuOffsetResult result;

		await using (new FileStream(subtitle, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			result = await danmaku.ChangeOffsetAsync(path, TimeSpan.FromSeconds(-1), cancellationToken);
		}

		DanmakuFileDto file = await danmaku.OpenFileAsync(path, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsTypeOf<DanmakuOffsetResult.SubtitleNotWritten>()
				.And.Member(static notWritten => notWritten.Subtitle, written => written.IsEqualTo(subtitle))
				.And.Member(static notWritten => notWritten.Error, static error => error.IsNotEmpty());
			await Assert.That(file.Source).IsEqualTo(new DanmakuFileSourceDto.Native("测试主播", "测试标题", TimeSpan.FromSeconds(-1)));
			await Assert.That(file.Entries.Select(static entry => entry.Time)).IsEquivalentTo([TimeSpan.FromSeconds(9)]);
			await Assert.That(await File.ReadAllTextAsync(subtitle, cancellationToken)).IsEqualTo("old");
		}
	}

	[Test]
	public async Task SubtitleSizeFallsBackToTheNextVideoWhenTheMp4IsIncompleteAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.mp4"), [0, 0, 0, 16, .. "ftypisom"u8, 0, 0, 0, 0, 0, 0, 0, 0, .. "mdat"u8], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.flv"), Flv(720, 1280), cancellationToken);

		await services.GetRequiredService<IDanmakuAppService>().ChangeOffsetAsync(path, TimeSpan.FromSeconds(1), cancellationToken);
		string subtitle = await File.ReadAllTextAsync(directory.Combine("20260102_030405.ass"), cancellationToken);

		await Assert.That(subtitle).Contains("PlayResX: 720").And.Contains("PlayResY: 1280");
	}

	[Test]
	public async Task OffsetIsClampedAndNoSubtitleWithoutAVideoAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(100)], cancellationToken);

		IDanmakuAppService danmaku = services.GetRequiredService<IDanmakuAppService>();
		DanmakuOffsetResult result = await danmaku.ChangeOffsetAsync(path, TimeSpan.FromMinutes(10), cancellationToken);
		DanmakuFileDto file = await danmaku.OpenFileAsync(path, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(result).IsEqualTo(new DanmakuOffsetResult.Updated(null));
			await Assert.That(file.Source).IsEqualTo(new DanmakuFileSourceDto.Native("测试主播", "测试标题", TimeSpan.FromSeconds(60)));
			await Assert.That(File.Exists(directory.Combine("20260102_030405.ass"))).IsFalse();
		}
	}

	[Test]
	public async Task HighlightIsCutFromTheVideoWithMarginsAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		CutRecorder cuts = new();
		await using ServiceProvider services = CreateServices(cuts);
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		string video = directory.Combine("20260102_030405.mp4");
		await File.WriteAllBytesAsync(video, [1], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.flv"), [1], cancellationToken);

		string destination = await services.GetRequiredService<IDanmakuAppService>().QueueHighlightExportAsync(path, Highlight, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(destination).IsEqualTo(directory.Combine("20260102_030405.highlight-010150.mp4"));
			await Assert.That(cuts.Cuts).IsEquivalentTo([new CutInput(video, destination, TimeSpan.FromSeconds(3710), TimeSpan.FromSeconds(3755))]);
		}
	}

	[Test]
	public async Task HighlightAvoidsTheOutputOfQueuedCutsAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		BackgroundTaskAppService tasks = services.GetRequiredService<BackgroundTaskAppService>();
		_ = tasks.Enqueue(BackgroundTaskKind.Cut, "cut", "queued", static (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token), targetPath: directory.Combine("20260102_030405.highlight-010150.mp4"));
		await tasks.Enqueue(BackgroundTaskKind.Cut, "cut", "failed", static (_, _) => Task.FromException(new InvalidOperationException()), targetPath: directory.Combine("20260102_030405.highlight-010150-2.mp4"));
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.mp4"), [1], cancellationToken);

		try
		{
			string destination = await services.GetRequiredService<IDanmakuAppService>().QueueHighlightExportAsync(path, Highlight, cancellationToken);

			await Assert.That(destination).IsEqualTo(directory.Combine("20260102_030405.highlight-010150-2.mp4"));
		}
		finally
		{
			await tasks.StopAsync();
		}
	}

	[Test]
	public async Task HighlightOfATitleEndingInFmp4KeepsTheWholeStemAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken, "20260102_030405_a_fmp4.xml");
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405_a_fmp4.mp4"), [1], cancellationToken);

		string destination = await services.GetRequiredService<IDanmakuAppService>().QueueHighlightExportAsync(path, Highlight, cancellationToken);

		await Assert.That(destination).IsEqualTo(directory.Combine("20260102_030405_a_fmp4.highlight-010150.mp4"));
	}

	[Test]
	public async Task HighlightWithoutAVideoIsRejectedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices();
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().QueueHighlightExportAsync(path, Highlight, cancellationToken)).WithMessage(AppLanguage.Current.DanmakuVideoNotFound.ToString("20260102_030405.xml"));

		await Assert.That(exception?.Failure).IsEqualTo(new DanmakuFailure.VideoNotFound("20260102_030405.xml"));
	}

	[Test]
	public async Task HighlightWithoutFFmpegIsReportedToTheUserAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using ServiceProvider services = CreateServices(new CutRecorder { Failure = new FFmpegNotFoundException() });
		string path = await WriteDanmakuAsync(directory, [DanmakuSamples.Comment(10)], cancellationToken);
		await File.WriteAllBytesAsync(directory.Combine("20260102_030405.flv"), [1], cancellationToken);

		UserFriendlyException? exception = await Assert.ThrowsExactlyAsync<UserFriendlyException>(() => services.GetRequiredService<IDanmakuAppService>().QueueHighlightExportAsync(path, Highlight, cancellationToken)).WithMessage(AppLanguage.Current.FFmpegNotFound);

		await Assert.That(exception?.Failure).IsEqualTo(new FFmpegFailure.NotFound());
	}

	[Test]
	[Arguments("a", "a_fmp4.mp4", "a.highlight-000005.mp4")]
	public async Task HighlightClipsKeepTheContainerAndDoNotLookLikeRecordingsAsync(string stem, string video, string expected)
	{
		string path = DanmakuAppService.GetHighlightPath(stem, video, TimeSpan.FromSeconds(5), static _ => false);

		using (Assert.Multiple())
		{
			await Assert.That(path).IsEqualTo(expected);
			await Assert.That(RecordingFileLayout.GetVideoPaths(stem)).DoesNotContain(path);
		}
	}

	[Test]
	public async Task ExistingHighlightClipsAreNotOverwrittenAsync()
	{
		HashSet<string> existing = ["a.highlight-000005.mp4", "a.highlight-000005-2.mp4"];

		await Assert.That(DanmakuAppService.GetHighlightPath("a", "a.mp4", TimeSpan.FromSeconds(5), existing.Contains)).IsEqualTo("a.highlight-000005-3.mp4");
	}

	private sealed class WritingRooms(string path) : IRoomDanmakuRegistry
	{
		public IDanmakuFeed? TrySubscribe(long roomId)
		{
			return null;
		}

		public bool IsWritingDanmakuFile(string candidate)
		{
			return candidate == path;
		}
	}

	private sealed class CutRecorder : MediaToolAppServiceStub
	{
		public ConcurrentQueue<CutInput> Cuts { get; } = new();

		public Exception? Failure { get; init; }

		public override Task QueueCutAsync(CutInput input, CancellationToken cancellationToken = default)
		{
			if (Failure is { } failure)
			{
				return Task.FromException(failure);
			}

			Cuts.Enqueue(input);
			return Task.CompletedTask;
		}
	}
}
