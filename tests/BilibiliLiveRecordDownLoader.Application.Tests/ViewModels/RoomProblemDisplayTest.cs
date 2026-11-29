using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using BilibiliLiveRecordDownLoader.ViewModels.Rooms;
using ReactiveUI.Primitives.Signals;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class RoomProblemDisplayTest
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
	// 小数点是逗号，能看出数字按的是格式区域性
	private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

	private static RoomSnapshot Connecting(RoomProblem? problem)
	{
		return new RoomSnapshot(new RoomSettingsDto { RoomId = 1 }, 0, "主播1", null, LiveStatus.Live, RecordStatus.Connecting, 0, null, problem);
	}

	private static RoomProblem.EndpointFailed Endpoint(EndpointFailure failure)
	{
		return new RoomProblem.EndpointFailed(new StreamCandidateDto.Listed(StreamFormat.Flv, StreamCodec.Avc), "a.test", failure);
	}

	private static string Endpoint(string reason)
	{
		return AppLanguage.Current.RecordingEndpointFailed.ToString("Flv/Avc", "a.test", reason);
	}

	public static IEnumerable<TestDataRow<Func<(RoomProblem Problem, string Expected)>>> ProblemCases()
	{
		yield return new(static () => (Endpoint(new EndpointFailure.Idle(TimeSpan.FromSeconds(1.5))), Endpoint(AppLanguage.Current.RecordingStreamIdle.ToString(TimeSpan.FromSeconds(1.5).TotalSeconds.ToString("0.#", AppLanguage.FormatCulture)))), DisplayName: "idle");
		yield return new(static () => (new RoomProblem.EndpointFailed(new StreamCandidateDto.Variant(StreamFormat.Fmp4, StreamCodec.Hevc, StreamQuality.OriginalTrueColor, "原画真彩"), "b.test", new EndpointFailure.StreamEnded()), AppLanguage.Current.RecordingEndpointFailed.ToString(AppLanguage.Current.RecordingVariantStream.ToString(StreamFormat.Fmp4, StreamCodec.Hevc, StreamQuality.OriginalTrueColor.GetDisplayName("原画真彩")), "b.test", AppLanguage.Current.RecordingStreamEnded)), DisplayName: "variant stream");
		yield return new(static () => (new RoomProblem.EndpointFailed(new StreamCandidateDto.Variant(StreamFormat.Fmp4, StreamCodec.Avc, new StreamQuality(12345), null), "b.test", new EndpointFailure.StreamEnded()), AppLanguage.Current.RecordingEndpointFailed.ToString(AppLanguage.Current.RecordingVariantStream.ToString(StreamFormat.Fmp4, StreamCodec.Avc, "12345"), "b.test", AppLanguage.Current.RecordingStreamEnded)), DisplayName: "variant stream of an unknown quality without a name");
		yield return new(static () => (new RoomProblem.StreamsUnavailable(new RoomProblem.EndpointFailed(new StreamCandidateDto.Listed(StreamFormat.Flv, StreamCodec.Av1), "c.test", new EndpointFailure.TimedOut())), AppLanguage.Current.RecordingStreamsUnavailable.ToString(AppLanguage.Current.RecordingEndpointFailed.ToString("Flv/Av1", "c.test", AppLanguage.Current.RecordingConnectionTimedOut))), DisplayName: "every stream unavailable");
		yield return new(static () => (new RoomProblem.WriteFailed(new RecordingWriteFailure.DrainTimedOut(TimeSpan.FromSeconds(1.5))), AppLanguage.Current.RecordingWriteDrainTimedOut.ToString(TimeSpan.FromSeconds(1.5).TotalSeconds.ToString("0.#", AppLanguage.FormatCulture))), DisplayName: "buffered data not written in time");
		yield return new(static () => (new RoomProblem.WriteFailed(new RecordingWriteFailure.StalledOnStop(64)), AppLanguage.Current.RecordingWriteStalledOnStop.ToString(64.ToString(AppLanguage.FormatCulture))), DisplayName: "data waiting for the disk when stopped");
		yield return new(static () => (new RoomProblem.RateLimited(), AppLanguage.Current.RequestRateLimited), DisplayName: "rate limited");
		yield return new(static () => (new RoomProblem.RequestTimedOut(), AppLanguage.Current.RequestTimedOut), DisplayName: "request timed out");
		yield return new(static () => (new RoomProblem.Other("请求超时"), "请求超时"), DisplayName: "exception message");
	}

	public static IEnumerable<TestDataRow<Func<(EndpointFailure Failure, string Expected)>>> EndpointFailureCases()
	{
		yield return new(static () => (new EndpointFailure.StreamEnded(), AppLanguage.Current.RecordingStreamEnded), DisplayName: "stream ended");
		yield return new(static () => (new EndpointFailure.StreamRestarted(), AppLanguage.Current.RecordingStreamRestarted), DisplayName: "new timeline");
		yield return new(static () => (new EndpointFailure.Idle(TimeSpan.FromSeconds(1.5)), AppLanguage.Current.RecordingStreamIdle.ToString(TimeSpan.FromSeconds(1.5).TotalSeconds.ToString("0.#", AppLanguage.FormatCulture))), DisplayName: "idle");
		yield return new(static () => (new EndpointFailure.TimedOut(), AppLanguage.Current.RecordingConnectionTimedOut), DisplayName: "connection timed out");
		yield return new(static () => (new EndpointFailure.WriteFailed(new RecordingWriteFailure.StalledOnStop(64)), AppLanguage.Current.RecordingWriteStalledOnStop.ToString(64.ToString(AppLanguage.FormatCulture))), DisplayName: "write failed");
		yield return new(static () => (new EndpointFailure.Other("connection reset"), "connection reset"), DisplayName: "exception message");
	}

	[Test]
	[MethodDataSource(nameof(ProblemCases))]
	public async Task ProblemDescribesItselfWithItsResourceTextAsync(RoomProblem problem, string expected)
	{
		await Assert.That(problem.DisplayText).IsEqualTo(expected);
	}

	[Test]
	[MethodDataSource(nameof(EndpointFailureCases))]
	public async Task EndpointFailureDescribesItselfWithItsResourceTextAsync(EndpointFailure failure, string expected)
	{
		await Assert.That(failure.DisplayText).IsEqualTo(expected);
	}

	[Test]
	[MethodDataSource(nameof(ProblemCases))]
	public async Task ProblemIsShownWithItsResourceTextAsync(RoomProblem problem, string expected)
	{
		using RoomItemViewModel room = new(Connecting(problem), false, new FakeRoomAppService(), TimeProvider.System);

		using (Assert.Multiple())
		{
			await Assert.That(room.StatusTip).IsEqualTo(expected);
			await Assert.That(room.HasError).IsTrue();
			await Assert.That(room.HelpText).IsEqualTo(expected);
		}
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task ShownProblemFollowsALanguageSwitchAsync()
	{
		using AppLanguageScope language = new(English, English);
		RoomProblem problem = new RoomProblem.StreamsUnavailable(new RoomProblem.EndpointFailed(new StreamCandidateDto.Variant(StreamFormat.Fmp4, StreamCodec.Hevc, StreamQuality.OriginalTrueColor, "2K 原画"), "a.test", new EndpointFailure.Idle(TimeSpan.FromSeconds(1.5))));
		using RoomListViewModel viewModel = CreateList(new FakeRoomAppService(Connecting(problem)));
		viewModel.StartMonitoring();
		string? before = viewModel.Rooms.Single().StatusTip;
		string expectedBefore = Describe(AppLanguage.Current.QualityOriginalTrueColor, "1.5");

		AppLanguage.SetCurrent(Chinese, German);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			// 中文界面用接口给这个直播间起的画质名称
			await Assert.That(viewModel.Rooms.Single().StatusTip).IsEqualTo(Describe("2K 原画", "1,5"));
		}

		static string Describe(string quality, string seconds)
		{
			return AppLanguage.Current.RecordingStreamsUnavailable.ToString(AppLanguage.Current.RecordingEndpointFailed.ToString(AppLanguage.Current.RecordingVariantStream.ToString(StreamFormat.Fmp4, StreamCodec.Hevc, quality), "a.test", AppLanguage.Current.RecordingStreamIdle.ToString(seconds)));
		}
	}

	private static RoomListViewModel CreateList(FakeRoomAppService rooms)
	{
		PlatformStub platform = new();
		RoomListViewModel viewModel = new(new DialogHostViewModel(), new LoginPromptStub(), rooms, new SettingsAppService(new FakeConfigManager()), new FakeDanmakuAppService(), platform, platform, new RecordingNotifications(), TimeProvider.System);
		viewModel.ApplySettings(AppConfig.CreateDefault().ToSettingsDto(), Signal.Return<string?>(null));
		return viewModel;
	}

	private sealed class FakeRoomAppService(params RoomSnapshot[] rooms) : RoomAppServiceStub
	{
		public override IReadOnlyList<RoomSnapshot> GetRooms()
		{
			return rooms;
		}
	}
}
