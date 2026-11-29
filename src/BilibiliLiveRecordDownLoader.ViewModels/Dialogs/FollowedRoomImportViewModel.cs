namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public sealed partial class FollowedRoomImportViewModel : DialogViewModel<bool>
{
	private readonly IRoomAppService _roomAppService;
	private readonly INotificationService _notifications;
	private readonly Action _showLogin;
	private readonly RoomSettingsDto _defaults = new() { RoomId = 0 };
	private readonly List<FollowedRoomItemViewModel> _rooms = [];
	private bool? _areAllVisibleSelected = false;
	private bool _isSelectingVisible;
	// 切换语言后按它们重新生成 ErrorMessage 和 LoadError
	private ILocalizedFailure? _error;
	private ILocalizedFailure? _loadError;

	public FollowedRoomImportViewModel(IRoomAppService roomAppService, INotificationService notifications, Action showLogin)
	{
		_roomAppService = roomAppService;
		_notifications = notifications;
		_showLogin = showLogin;
		IsRecordingEnabled = _defaults.IsRecordingEnabled;
		IsDanmakuEnabled = _defaults.IsDanmakuEnabled;
		IsNotificationEnabled = _defaults.IsNotificationEnabled;

		CanImport = this.WhenChanged(static viewModel => viewModel.State, static viewModel => viewModel.SelectedCount, static (state, count) => state is FollowedRoomLoadState.Loaded && count > 0);

		this.WhenChanged(static viewModel => viewModel.SearchText)
			.Skip(1)
			.Subscribe(_ => ApplyFilter())
			.DisposeWith(Disposables);

		OnLanguageChanged(UpdateTexts);
		UpdateTexts();

		ImportCommand.DisposeWith(Disposables);
		ReloadCommand.DisposeWith(Disposables);
		LoginCommand.DisposeWith(Disposables);
	}

	public override string Title => AppLanguage.Current.ImportFollowedRooms;

	public ObservableCollection<FollowedRoomItemViewModel> VisibleRooms { get; } = [];

	public IObservable<bool> CanImport { get; }

	[Reactive]
	public partial FollowedRoomLoadState State { get; private set; }

	[Reactive]
	public partial string? SearchText { get; set; }

	[Reactive]
	public partial bool IsRecordingEnabled { get; set; }

	[Reactive]
	public partial bool IsDanmakuEnabled { get; set; }

	[Reactive]
	public partial bool IsNotificationEnabled { get; set; }

	[Reactive]
	public partial bool HasRooms { get; private set; }

	[Reactive]
	public partial bool IsLoading { get; private set; }

	[Reactive]
	public partial bool IsEmpty { get; private set; }

	[Reactive]
	public partial bool HasVisibleRooms { get; private set; }

	[Reactive]
	public partial bool HasSelectableVisibleRooms { get; private set; }

	[Reactive]
	public partial int SelectedCount { get; private set; }

	[Reactive]
	public partial string ImportText { get; private set; } = string.Empty;

	[Reactive]
	public partial string? SummaryText { get; private set; }

	[Reactive]
	public partial string? LoadError { get; private set; }

	[Reactive]
	public partial string? ErrorMessage { get; private set; }

	public bool? AreAllVisibleSelected
	{
		get => _areAllVisibleSelected;
		set
		{
			_isSelectingVisible = true;

			try
			{
				foreach (FollowedRoomItemViewModel room in VisibleRooms)
				{
					room.IsSelected = value is true;
				}
			}
			finally
			{
				_isSelectingVisible = false;
			}

			UpdateSelection();
			// 复选框自己切换后的值可能与实际选中状态不同，比如可见的房间都已添加
			this.RaisePropertyChanged();
		}
	}

	public override void OnOpened()
	{
		Forget(LoadAsync);
	}

	[ReactiveCommand]
	private void Reload()
	{
		Forget(LoadAsync);
	}

	[ReactiveCommand]
	private void Login()
	{
		Dismiss();
		_showLogin();
	}

	[ReactiveCommand(CanExecute = nameof(CanImport))]
	private async Task ImportAsync(CancellationToken cancellationToken)
	{
		FollowedRoomItemViewModel[] selected = [.. _rooms.Where(static room => room.IsSelected)];

		if (selected.Length is 0)
		{
			return;
		}

		ShowError(null);
		IsBusy = true;

		try
		{
			RoomSettingsDto settings = _defaults with { IsRecordingEnabled = IsRecordingEnabled, IsDanmakuEnabled = IsDanmakuEnabled, IsNotificationEnabled = IsNotificationEnabled };
			IReadOnlyList<RoomAddResult> results = await _roomAppService.AddRangeAsync([.. selected.Select(room => settings with { RoomId = room.RoomId })], cancellationToken);
			List<(string RoomName, RoomLookupFailure Failure)> failures = [];

			foreach ((FollowedRoomItemViewModel room, RoomAddResult result) in selected.Zip(results))
			{
				RoomLookupFailure? failure = result switch
				{
					RoomAddResult.Added or RoomAddResult.Skipped => null,
					RoomAddResult.Failed failed => failed.Failure
				};

				if (failure is null)
				{
					room.MarkAdded();
				}
				else
				{
					failures.Add((room.DisplayName, failure));
				}
			}

			int added = results.Count(static result => result is RoomAddResult.Added);

			if (added > 0)
			{
				_notifications.Show(AppLanguage.Current.ImportFollowedRooms, AppLanguage.Current.RoomsImported.ToString(added.ToString(CultureInfo.CurrentCulture)), AppNotificationType.Success);
			}

			if (failures.Count is 0)
			{
				Close(true);
				return;
			}

			ShowError(new ImportFailures([.. failures]));
			UpdateSelection();
		}
		// 房间服务只在房间已经随退出停止时抛这个异常，程序马上就关，不留提示
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			ShowError(ExceptionFailure.Of(exception));
		}
		finally
		{
			IsBusy = false;
		}
	}

	private async Task LoadAsync(CancellationToken cancellationToken)
	{
		ClearRooms();
		ShowLoadError(null);
		ShowError(null);
		State = FollowedRoomLoadState.Loading;
		UpdateTexts();

		try
		{
			await foreach (FollowedRoomDto dto in _roomAppService.GetFollowedRoomsAsync(cancellationToken))
			{
				FollowedRoomItemViewModel room = new(dto, OnSelectionChanged);
				_rooms.Add(room);

				if (Matches(room))
				{
					VisibleRooms.Add(room);
				}

				UpdateTexts();
			}

			State = FollowedRoomLoadState.Loaded;
		}
		catch (LoginRequiredException)
		{
			ClearRooms();
			State = FollowedRoomLoadState.LoginRequired;
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			ClearRooms();
			ShowLoadError(ExceptionFailure.Of(exception));
			State = FollowedRoomLoadState.Failed;
		}

		UpdateTexts();
	}

	private void ClearRooms()
	{
		_rooms.Clear();
		VisibleRooms.Clear();
	}

	private void ApplyFilter()
	{
		VisibleRooms.Clear();

		foreach (FollowedRoomItemViewModel room in _rooms.Where(Matches))
		{
			VisibleRooms.Add(room);
		}

		UpdateTexts();
	}

	private bool Matches(FollowedRoomItemViewModel room)
	{
		return SearchText?.Trim() is not { Length: > 0 } keyword || room.Matches(keyword);
	}

	private void OnSelectionChanged()
	{
		if (!_isSelectingVisible)
		{
			UpdateSelection();
		}
	}

	private void UpdateTexts()
	{
		ErrorMessage = _error?.DisplayText;
		LoadError = _loadError?.DisplayText;
		HasRooms = _rooms.Count > 0;
		HasVisibleRooms = VisibleRooms.Count > 0;
		IsLoading = State is FollowedRoomLoadState.Loading;
		IsEmpty = State is FollowedRoomLoadState.Loaded && !HasRooms;

		string total = _rooms.Count.ToString(CultureInfo.CurrentCulture);
		SummaryText = State switch
		{
			FollowedRoomLoadState.Loading => AppLanguage.Current.LoadingFollowedRooms.ToString(total),
			FollowedRoomLoadState.Loaded when HasRooms => AppLanguage.Current.FollowedRoomsSummary.ToString(total, _rooms.Count(static room => room.LiveStatus is LiveStatus.Live).ToString(CultureInfo.CurrentCulture)),
			FollowedRoomLoadState.Loaded or FollowedRoomLoadState.LoginRequired or FollowedRoomLoadState.Failed => null
		};

		UpdateSelection();
	}

	private void ShowError(ILocalizedFailure? failure)
	{
		(_error, ErrorMessage) = (failure, failure?.DisplayText);
	}

	private void ShowLoadError(ILocalizedFailure? failure)
	{
		(_loadError, LoadError) = (failure, failure?.DisplayText);
	}

	private void UpdateSelection()
	{
		SelectedCount = _rooms.Count(static room => room.IsSelected);
		ImportText = SelectedCount is 0 ? AppLanguage.Current.Import : AppLanguage.Current.ImportCount.ToString(SelectedCount.ToString(CultureInfo.CurrentCulture));

		FollowedRoomItemViewModel[] selectable = [.. VisibleRooms.Where(static room => !room.IsAdded)];
		HasSelectableVisibleRooms = selectable.Length > 0;

		bool? areAllVisibleSelected = selectable.Count(static room => room.IsSelected) switch
		{
			0 => false,
			var count when count == selectable.Length => true,
			_ => null
		};

		if (_areAllVisibleSelected != areAllVisibleSelected)
		{
			_areAllVisibleSelected = areAllVisibleSelected;
			this.RaisePropertyChanged(nameof(AreAllVisibleSelected));
		}
	}

	// 部分直播间导入失败时，逐个列出名字和原因
	private sealed record ImportFailures(IReadOnlyList<(string RoomName, RoomLookupFailure Failure)> Rooms) : ILocalizedFailure
	{
		public string DisplayText => string.Join(Environment.NewLine, [AppLanguage.Current.RoomsImportFailed.ToString(Rooms.Count.ToString(AppLanguage.FormatCulture)), .. Rooms.Select(static room => AppLanguage.Current.NamedReason.ToString(room.RoomName, room.Failure.DisplayText))]);
	}
}
