namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public sealed partial class RoomEditorViewModel : DialogViewModel<RoomSettingsDto>
{
	private readonly RoomSettingsDto _original;
	private readonly Func<RoomSettingsDto, CancellationToken, Task> _submit;
	private readonly decimal _globalDanmakuOffsetSeconds;

	public RoomEditorViewModel(RoomSettingsDto? existing, AppSettingsDto globalSettings, Func<RoomSettingsDto, CancellationToken, Task> submit)
	{
		_submit = submit;
		IsNew = existing is null;
		_original = existing ?? new RoomSettingsDto { RoomId = 0 };

		RoomIdText = IsNew ? string.Empty : _original.RoomId.ToString(CultureInfo.InvariantCulture);
		IsRecordingEnabled = _original.IsRecordingEnabled;
		IsNotificationEnabled = _original.IsNotificationEnabled;
		IsDanmakuEnabled = _original.IsDanmakuEnabled;
		DanmakuOffsetSeconds = _original.DanmakuOffset is { } offset ? (decimal)offset.TotalSeconds : null;
		_globalDanmakuOffsetSeconds = (decimal)globalSettings.DanmakuOffset.TotalSeconds;
		// 手改配置或以后新增的画质不在选项里，按自定义显示它的 qn
		SelectedQuality = QualityOptions.FirstOrDefault(option => option.Quality == _original.Quality) ?? QualityOption.Custom;
		CustomQnText = IsCustomQuality ? _original.Quality.Qn.ToString(CultureInfo.InvariantCulture) : string.Empty;
		ConvertToMp4 = new ChoiceOption(_original.ConvertToMp4);
		DeleteAfterConvert = new ChoiceOption(_original.DeleteAfterConvert);
		SplitMode = _original.SplitMode is { } splitMode ? new ChoiceOption(splitMode) : ChoiceOption.Inherit;
		SplitOnTitleChange = new ChoiceOption(_original.SplitOnTitleChange);

		SplitDurationMinutes = (decimal)(_original.SplitDuration ?? globalSettings.SplitDuration).TotalMinutes;
		SplitSizeMebibytes = _original.SplitSizeMebibytes ?? globalSettings.SplitSizeMebibytes;
		OverrideCodecPriority = _original.CodecPriority is not null;
		OverrideFormatPriority = _original.FormatPriority is not null;
		CodecPriority = PriorityListViewModel.Create(_original.CodecPriority ?? globalSettings.CodecPriority).DisposeWith(Disposables);
		FormatPriority = PriorityListViewModel.Create(_original.FormatPriority ?? globalSettings.FormatPriority).DisposeWith(Disposables);
		StatusCheckIntervalSeconds = (decimal)_original.StatusCheckInterval.TotalSeconds;
		DanmuReconnectDelaySeconds = (decimal)_original.DanmuReconnectDelay.TotalSeconds;
		StreamReconnectDelaySeconds = (decimal)_original.StreamReconnectDelay.TotalSeconds;
		StreamConnectTimeoutSeconds = (decimal)_original.StreamConnectTimeout.TotalSeconds;
		StreamIdleTimeoutSeconds = (decimal)_original.StreamIdleTimeout.TotalSeconds;

		CanSave = this.WhenChanged(static viewModel => viewModel.RoomIdText, static viewModel => viewModel.SelectedQuality, static viewModel => viewModel.CustomQnText, static (text, quality, qn) => TryParseRoomId(text, out _) && ParseQuality(quality, qn) is not null);
		SaveCommand.DisposeWith(Disposables);

		StreamQuality lastQuality = _original.Quality;
		string? prefilledQn = null;

		this.WhenChanged(static viewModel => viewModel.SelectedQuality)
			.Subscribe
			(option =>
				{
					if (option.Quality is { } quality)
					{
						lastQuality = quality;
					}
					// 从刚才选的画质的 qn 改起，改过的不动
					else if (string.IsNullOrWhiteSpace(CustomQnText) || CustomQnText == prefilledQn)
					{
						CustomQnText = prefilledQn = lastQuality.Qn.ToString(CultureInfo.InvariantCulture);
					}
				}
			)
			.DisposeWith(Disposables);

		this.WhenChanged(static viewModel => viewModel.RoomIdText)
			.Subscribe(_ => Error = null)
			.DisposeWith(Disposables);
	}

	public bool IsNew { get; }

	public override string Title => IsNew ? AppLanguage.Current.AddRoom : AppLanguage.Current.EditRoom;

	public IReadOnlyList<QualityOption> QualityOptions { get; } = QualityOption.All;

	public IReadOnlyList<ChoiceOption> SplitModeOptions { get; } = ChoiceOption.InheritOr<RecordingSplitMode>();

	public IReadOnlyList<ChoiceOption> ToggleOptions { get; } = ChoiceOption.Toggles;

	public PriorityListViewModel CodecPriority { get; }

	public PriorityListViewModel FormatPriority { get; }

	public IObservable<bool> CanSave { get; }

	[Reactive(nameof(RoomIdError))]
	public partial string RoomIdText { get; set; }

	public string? RoomIdError => string.IsNullOrWhiteSpace(RoomIdText) || TryParseRoomId(RoomIdText, out _) ? null : AppLanguage.Current.InvalidRoomId;

	[Reactive]
	public partial bool IsRecordingEnabled { get; set; }

	[Reactive]
	public partial bool IsNotificationEnabled { get; set; }

	[Reactive]
	public partial bool IsDanmakuEnabled { get; set; }

	[Reactive]
	public partial decimal? DanmakuOffsetSeconds { get; set; }

	public string DanmakuOffsetPlaceholder => AppLanguage.Current.InheritValue.ToString(_globalDanmakuOffsetSeconds.ToString("0.###", AppLanguage.FormatCulture));

	[Reactive(nameof(IsCustomQuality), nameof(CustomQnError))]
	public partial QualityOption SelectedQuality { get; set; }

	[Reactive(nameof(CustomQnError))]
	public partial string CustomQnText { get; set; }

	public bool IsCustomQuality => SelectedQuality.Quality is null;

	public string? CustomQnError => string.IsNullOrWhiteSpace(CustomQnText) || ParseQuality(SelectedQuality, CustomQnText) is not null ? null : AppLanguage.Current.InvalidQn;

	[Reactive]
	public partial ChoiceOption ConvertToMp4 { get; set; }

	[Reactive]
	public partial ChoiceOption DeleteAfterConvert { get; set; }

	[Reactive(nameof(IsSplitByDuration), nameof(IsSplitBySize))]
	public partial ChoiceOption SplitMode { get; set; }

	public bool IsSplitByDuration => SplitMode.Value is RecordingSplitMode.Duration;

	public bool IsSplitBySize => SplitMode.Value is RecordingSplitMode.Size;

	[Reactive]
	public partial decimal SplitDurationMinutes { get; set; }

	[Reactive]
	public partial decimal SplitSizeMebibytes { get; set; }

	[Reactive]
	public partial ChoiceOption SplitOnTitleChange { get; set; }

	[Reactive]
	public partial bool OverrideCodecPriority { get; set; }

	[Reactive]
	public partial bool OverrideFormatPriority { get; set; }

	[Reactive]
	public partial decimal StatusCheckIntervalSeconds { get; set; }

	[Reactive]
	public partial decimal DanmuReconnectDelaySeconds { get; set; }

	[Reactive]
	public partial decimal StreamReconnectDelaySeconds { get; set; }

	[Reactive]
	public partial decimal StreamConnectTimeoutSeconds { get; set; }

	[Reactive]
	public partial decimal StreamIdleTimeoutSeconds { get; set; }

	protected override void RefreshLanguage()
	{
		base.RefreshLanguage();
		this.RaisePropertyChanged(nameof(RoomIdError));
		this.RaisePropertyChanged(nameof(CustomQnError));
		this.RaisePropertyChanged(nameof(DanmakuOffsetPlaceholder));
	}

	[ReactiveCommand(CanExecute = nameof(CanSave))]
	private async Task SaveAsync(CancellationToken cancellationToken)
	{
		if (!TryParseRoomId(RoomIdText, out long roomId) || ParseQuality(SelectedQuality, CustomQnText) is not { } quality)
		{
			return;
		}

		RoomSettingsDto settings = _original with
		{
			RoomId = roomId,
			IsRecordingEnabled = IsRecordingEnabled,
			IsNotificationEnabled = IsNotificationEnabled,
			IsDanmakuEnabled = IsDanmakuEnabled,
			DanmakuOffset = DanmakuOffsetSeconds is { } seconds ? ConfigValues.DanmakuOffsetFromSeconds(seconds) : null,
			Quality = quality,
			CodecPriority = OverrideCodecPriority ? CodecPriority.GetValues<StreamCodec>() : null,
			FormatPriority = OverrideFormatPriority ? FormatPriority.GetValues<StreamFormat>() : null,
			ConvertToMp4 = ConvertToMp4.As<bool>(),
			DeleteAfterConvert = DeleteAfterConvert.As<bool>(),
			SplitMode = SplitMode.As<RecordingSplitMode>(),
			SplitDuration = IsSplitByDuration ? TimeSpan.FromMinutes((double)SplitDurationMinutes) : null,
			SplitSizeMebibytes = IsSplitBySize ? (long)SplitSizeMebibytes : null,
			SplitOnTitleChange = SplitOnTitleChange.As<bool>(),
			StatusCheckInterval = TimeSpan.FromSeconds((double)StatusCheckIntervalSeconds),
			DanmuReconnectDelay = TimeSpan.FromSeconds((double)DanmuReconnectDelaySeconds),
			StreamReconnectDelay = TimeSpan.FromSeconds((double)StreamReconnectDelaySeconds),
			StreamConnectTimeout = TimeSpan.FromSeconds((double)StreamConnectTimeoutSeconds),
			StreamIdleTimeout = TimeSpan.FromSeconds((double)StreamIdleTimeoutSeconds)
		};

		Error = null;
		IsBusy = true;

		try
		{
			await _submit(settings, cancellationToken);
			Close(settings);
		}
		// 房间服务只在房间已经随退出停止时抛这个异常，程序马上就关，不留提示
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			Error = ExceptionFailure.Of(exception);
		}
		finally
		{
			IsBusy = false;
		}
	}

	private static bool TryParseRoomId(string? text, out long roomId)
	{
		return long.TryParse(TrimInput(text), NumberStyles.None, CultureInfo.InvariantCulture, out roomId) && roomId > 0;
	}

	private static StreamQuality? ParseQuality(QualityOption option, string? customQn)
	{
		return option.Quality ?? (StreamQuality.TryParse(TrimInput(customQn), out StreamQuality quality) ? quality : null);
	}

	// 不用 NumberStyles 的空白选项：它不认全角空格
	private static ReadOnlySpan<char> TrimInput(string? text)
	{
		return text.AsSpan().Trim();
	}
}
