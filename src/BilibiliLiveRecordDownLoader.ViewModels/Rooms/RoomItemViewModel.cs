namespace BilibiliLiveRecordDownLoader.ViewModels.Rooms;

public sealed partial class RoomItemViewModel : ViewModelBase
{
	private readonly IRoomAppService _roomAppService;
	private readonly TimeProvider _timeProvider;
	private bool _isApplying;
	private bool _hasCookie;

	public RoomItemViewModel(RoomSnapshot snapshot, bool hasCookie, IRoomAppService roomAppService, TimeProvider timeProvider)
	{
		_roomAppService = roomAppService;
		_timeProvider = timeProvider;
		RoomId = snapshot.RoomId;
		Settings = snapshot.Settings;
		Apply(snapshot, hasCookie);

		this.WhenChanged(static viewModel => viewModel.IsRecordingEnabled, static viewModel => viewModel.IsNotificationEnabled, static viewModel => viewModel.IsDanmakuEnabled, static (recording, notification, danmaku) => (recording, notification, danmaku))
			.Skip(1)
			.Subscribe(OnTogglesChanged)
			.DisposeWith(Disposables);
	}

	public long RoomId { get; }

	internal Action<Exception>? ReportSaveFailure { get; init; }

	public RoomSettingsDto Settings { get; private set; }

	public int Order { get; internal set; }

	[Reactive]
	public partial string DisplayName { get; private set; } = string.Empty;

	[Reactive]
	public partial string Subtitle { get; private set; } = string.Empty;

	[Reactive]
	public partial string? Title { get; private set; }

	[Reactive]
	public partial LiveStatus LiveStatus { get; private set; }

	[Reactive]
	public partial RecordStatus RecordStatus { get; private set; }

	[Reactive]
	public partial Enum Status { get; private set; } = LiveStatus.Unknown;

	[Reactive]
	public partial string? StatusTip { get; private set; }

	[Reactive]
	public partial bool HasError { get; private set; }

	[Reactive]
	public partial bool IsRecording { get; private set; }

	// 筛选、汇总和排序只看视频
	[Reactive]
	public partial bool IsRecordingDanmakuOnly { get; private set; }

	[Reactive]
	public partial bool IsRecordingDanmaku { get; private set; }

	[Reactive]
	public partial string StreamInfo { get; private set; } = string.Empty;

	[Reactive]
	public partial string QualityText { get; private set; } = string.Empty;

	[Reactive]
	public partial bool IsQualityRestricted { get; private set; }

	[Reactive]
	public partial string? QualityRestrictionTip { get; private set; }

	// 录不上的原因和画质受限不会同时出现
	[Reactive]
	public partial string? HelpText { get; private set; }

	[Reactive]
	public partial string RecordingInfo { get; private set; } = string.Empty;

	[Reactive]
	public partial bool IsRecordingEnabled { get; set; }

	[Reactive]
	public partial bool IsNotificationEnabled { get; set; }

	[Reactive]
	public partial bool IsDanmakuEnabled { get; set; }

	// hasCookie 是现在有没有配 Cookie，受限原因是按请求候选流时的身份判断的
	internal void Apply(RoomSnapshot snapshot, bool hasCookie)
	{
		_isApplying = true;
		_hasCookie = hasCookie;

		try
		{
			string roomId = RoomId.ToString(CultureInfo.InvariantCulture);
			string id = snapshot.ShortId > 0 ? string.Create(CultureInfo.InvariantCulture, $"{roomId} ({snapshot.ShortId})") : roomId;

			Settings = snapshot.Settings;
			(DisplayName, Subtitle) = (snapshot.UserName, snapshot.Title) switch
			{
				({ Length: > 0 } userName, { Length: > 0 } title) => (userName, $"{id} · {title}"),
				({ Length: > 0 } userName, _) => (userName, id),
				(_, var title) => (id, title ?? string.Empty)
			};
			Title = snapshot.Title;
			LiveStatus = snapshot.LiveStatus;
			RecordStatus = snapshot.RecordStatus;
			Status = snapshot.RecordStatus is RecordStatus.Idle ? snapshot.LiveStatus : snapshot.RecordStatus;
			StatusTip = snapshot is { Recording: null, RecordStatus: RecordStatus.Connecting, LastError: { } problem } ? Describe(problem) : null;
			HasError = StatusTip is not null;
			IsRecording = snapshot.RecordStatus is RecordStatus.Recording;
			IsRecordingDanmaku = snapshot.Danmaku.IsRecording;
			IsRecordingDanmakuOnly = IsRecordingDanmaku && !IsRecording;
			(StreamInfo, QualityText, RecordingInfo) = snapshot.Recording is { } recording
				? ($"{StreamLabels.Of(recording.Format)} · {StreamLabels.Of(recording.Codec)}", StreamLabels.Of(recording.Quality, recording.QualityNames), $"{ByteSize.Format(snapshot.BytesPerSecond)}/s · {FormatDuration(recording.StartedAt)}")
				: (string.Empty, string.Empty, string.Empty);
			QualityRestrictionTip = snapshot.Recording is { Restriction: { } restriction } restricted ? DescribeRestriction(restriction, restricted, hasCookie) : null;
			IsQualityRestricted = QualityRestrictionTip is not null;
			HelpText = StatusTip ?? QualityRestrictionTip;
			IsRecordingEnabled = snapshot.Settings.IsRecordingEnabled;
			IsNotificationEnabled = snapshot.Settings.IsNotificationEnabled;
			IsDanmakuEnabled = snapshot.Settings.IsDanmakuEnabled;
		}
		finally
		{
			_isApplying = false;
		}
	}

	private static string Describe(RoomProblem problem)
	{
		return problem switch
		{
			RoomProblem.EndpointFailed failed => Describe(failed),
			RoomProblem.NoStreamOffered => AppLanguage.Current.RecordingNoStreamOffered,
			RoomProblem.NoStreamLeft => AppLanguage.Current.RecordingNoStreamLeft,
			RoomProblem.StreamsUnavailable unavailable => AppLanguage.Current.RecordingStreamsUnavailable.ToString(Describe(unavailable.Last)),
			RoomProblem.WriteFailed writeFailed => writeFailed.Failure.DisplayText,
			RoomProblem.RateLimited => AppLanguage.Current.RequestRateLimited,
			RoomProblem.RequestTimedOut => AppLanguage.Current.RequestTimedOut,
			RoomProblem.Other other => other.Message
		};
	}

	private static string Describe(RoomProblem.EndpointFailed failed)
	{
		string stream = failed.Stream switch
		{
			StreamCandidateDto.Listed listed => $"{listed.Format}/{listed.Codec}",
			StreamCandidateDto.Variant variant => AppLanguage.Current.RecordingVariantStream.ToString(variant.Format, variant.Codec, variant.Quality.GetDisplayName(variant.QualityName))
		};
		string reason = failed.Failure switch
		{
			EndpointFailure.StreamEnded => AppLanguage.Current.RecordingStreamEnded,
			EndpointFailure.StreamRestarted => AppLanguage.Current.RecordingStreamRestarted,
			EndpointFailure.Idle idle => AppLanguage.Current.RecordingStreamIdle.ToString(idle.Timeout.TotalSeconds.ToString("0.#", AppLanguage.FormatCulture)),
			EndpointFailure.TimedOut => AppLanguage.Current.RecordingConnectionTimedOut,
			EndpointFailure.WriteFailed writeFailed => writeFailed.Failure.DisplayText,
			EndpointFailure.Other other => other.Message
		};

		return AppLanguage.Current.RecordingEndpointFailed.ToString(stream, failed.Host, reason);
	}

	private static string DescribeRestriction(QualityRestriction restriction, ActiveRecordingDto recording, bool hasCookie)
	{
		return restriction switch
		{
			QualityRestriction.OtherCodecUnavailable other => AppLanguage.Current.QualityRestrictedByCodecUnavailable.ToString(StreamLabels.Of(other.Codec), Name(other.Quality)),
			// 录制没断就不会重新请求候选流，登录之后仍是登录前的画质
			QualityRestriction.NotLoggedIn notLoggedIn when hasCookie => AppLanguage.Current.QualityRestrictedLoggedIn.ToString(Name(notLoggedIn.Highest)),
			QualityRestriction.NotLoggedIn notLoggedIn => AppLanguage.Current.QualityRestrictedNotLoggedIn.ToString(Name(recording.Quality), Name(notLoggedIn.Highest)),
			QualityRestriction.LoginMayHaveExpired expired => AppLanguage.Current.QualityRestrictedLoginMayHaveExpired.ToString(Name(expired.Highest), Name(recording.Quality))
		};

		string Name(StreamQuality quality)
		{
			return StreamLabels.Of(quality, recording.QualityNames);
		}
	}

	private string FormatDuration(DateTimeOffset startedAt)
	{
		TimeSpan elapsed = _timeProvider.GetUtcNow() - startedAt;

		return elapsed > TimeSpan.Zero ? string.Create(CultureInfo.InvariantCulture, $"{(int)elapsed.TotalHours}:{elapsed:mm\\:ss}") : "0:00:00";
	}

	private void OnTogglesChanged((bool IsRecordingEnabled, bool IsNotificationEnabled, bool IsDanmakuEnabled) toggles)
	{
		if (_isApplying)
		{
			return;
		}

		RoomSettingsDto settings = Settings with { IsRecordingEnabled = toggles.IsRecordingEnabled, IsNotificationEnabled = toggles.IsNotificationEnabled, IsDanmakuEnabled = toggles.IsDanmakuEnabled };
		Settings = settings;

		Action<Exception> reportFailure = ReportSaveFailure ?? RxState.DefaultExceptionHandler.OnNext;
		Forget(SaveAsync);

		async Task SaveAsync(CancellationToken cancellationToken)
		{
			// 保存同步失败时，回滚嵌在这次变更通知里，其通知在 _isApplying 复位后才送达，旧值会再被保存一次
			await Task.Yield();

			try
			{
				await _roomAppService.UpdateAsync(settings, cancellationToken);
			}
			catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
			{
				if (_roomAppService.GetRooms().FirstOrDefault(room => room.RoomId == RoomId) is { } snapshot)
				{
					Apply(snapshot, _hasCookie);
				}

				reportFailure(exception);
			}
		}
	}
}
