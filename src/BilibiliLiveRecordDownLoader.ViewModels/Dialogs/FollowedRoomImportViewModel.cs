namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public sealed partial class FollowedRoomImportViewModel : DialogViewModel<bool>
{
	private readonly IRoomAppService _roomAppService;
	private readonly INotificationService _notifications;
	private readonly Action _showLogin;
	private readonly RoomSettingsDto _defaults = new() { RoomId = 0 };
	private readonly List<FollowedRoomItemViewModel> _rooms = [];
	private bool _isUpdatingSelection;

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

		UpdateSummary();

		ImportCommand.DisposeWith(Disposables);
		ReloadCommand.DisposeWith(Disposables);
		LoginCommand.DisposeWith(Disposables);
	}

	public override string Title => AppLanguage.Current.ImportFollowedRooms;

	public RangeObservableCollection<FollowedRoomItemViewModel> VisibleRooms { get; } = [];

	public IObservable<bool> CanImport { get; }

	[Reactive(nameof(IsLoading), nameof(IsEmpty))]
	public partial FollowedRoomLoadState State { get; private set; }

	[Reactive]
	public partial string? SearchText { get; set; }

	[Reactive]
	public partial bool IsRecordingEnabled { get; set; }

	[Reactive]
	public partial bool IsDanmakuEnabled { get; set; }

	[Reactive]
	public partial bool IsNotificationEnabled { get; set; }

	[Reactive(nameof(IsEmpty))]
	public partial bool HasRooms { get; private set; }

	public bool IsLoading => State is FollowedRoomLoadState.Loading;

	public bool IsEmpty => State is FollowedRoomLoadState.Loaded && !HasRooms;

	[Reactive]
	public partial bool HasVisibleRooms { get; private set; }

	[Reactive(nameof(HasSelectableVisibleRooms), nameof(AreAllVisibleSelected))]
	private partial (bool AnySelected, bool AnyUnselected) VisibleSelection { get; set; }

	public bool HasSelectableVisibleRooms => VisibleSelection is not (false, false);

	[Reactive(nameof(ImportText))]
	public partial int SelectedCount { get; private set; }

	public string ImportText => SelectedCount is 0 ? AppLanguage.Current.Import : AppLanguage.Current.ImportCount.ToString(SelectedCount.ToString(CultureInfo.CurrentCulture));

	[Reactive]
	public partial string? SummaryText { get; private set; }

	[Reactive(nameof(LoadError))]
	private partial ILocalizedFailure? LoadFailure { get; set; }

	public string? LoadError => LoadFailure?.DisplayText;

	public bool? AreAllVisibleSelected
	{
		get => VisibleSelection switch
		{
			(false, _) => false,
			(true, false) => true,
			(true, true) => null
		};
		set
		{
			ChangeSelection(() =>
			{
				foreach (FollowedRoomItemViewModel room in VisibleRooms)
				{
					room.IsSelected = value is true;
				}
			});

			// 复选框自己切换后的值可能与实际选中状态不同，比如可见的房间都已添加
			if (value != AreAllVisibleSelected)
			{
				this.RaisePropertyChanged();
			}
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

		Error = null;
		IsBusy = true;

		try
		{
			RoomSettingsDto settings = _defaults with { IsRecordingEnabled = IsRecordingEnabled, IsDanmakuEnabled = IsDanmakuEnabled, IsNotificationEnabled = IsNotificationEnabled };
			IReadOnlyList<RoomAddResult> results = await _roomAppService.AddRangeAsync([.. selected.Select(room => settings with { RoomId = room.RoomId })], cancellationToken);
			List<(string RoomName, RoomLookupFailure Failure)> failures = [];

			ChangeSelection(() =>
			{
				foreach ((FollowedRoomItemViewModel room, RoomAddResult result) in selected.Zip(results))
				{
					switch (result)
					{
						case RoomAddResult.Added or RoomAddResult.Skipped:
							room.MarkAdded();
							break;
						case RoomAddResult.Failed failed:
							failures.Add((room.DisplayName, failed.Failure));
							break;
					}
				}
			});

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

			Error = new ImportFailures(failures);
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

	private async Task LoadAsync(CancellationToken cancellationToken)
	{
		ClearRooms();
		LoadFailure = null;
		Error = null;
		State = FollowedRoomLoadState.Loading;
		UpdateSummary();

		try
		{
			Action onSelectionChanged = UpdateSelection;
			await foreach (FollowedRoomDto dto in _roomAppService.GetFollowedRoomsAsync(cancellationToken))
			{
				FollowedRoomItemViewModel room = new(dto, onSelectionChanged);
				_rooms.Add(room);
				HasRooms = true;

				if (room.Matches(SearchText))
				{
					VisibleRooms.Add(room);
					HasVisibleRooms = true;

					if (!room.IsAdded)
					{
						VisibleSelection = (VisibleSelection.AnySelected, true);
					}
				}

				UpdateSummary();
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
			LoadFailure = ExceptionFailure.Of(exception);
			State = FollowedRoomLoadState.Failed;
		}

		UpdateSummary();
	}

	private void ClearRooms()
	{
		_rooms.Clear();
		VisibleRooms.Clear();
		HasRooms = false;
		HasVisibleRooms = false;
		VisibleSelection = default;
		SelectedCount = 0;
	}

	private void ApplyFilter()
	{
		VisibleRooms.Reset(_rooms.Where(room => room.Matches(SearchText)));
		HasVisibleRooms = VisibleRooms.Count > 0;
		UpdateVisibleSelection();
	}

	private void ChangeSelection(Action change)
	{
		_isUpdatingSelection = true;

		try
		{
			change();
		}
		finally
		{
			_isUpdatingSelection = false;
			UpdateSelection();
		}
	}

	protected override void RefreshLanguage()
	{
		base.RefreshLanguage();
		this.RaisePropertyChanged(nameof(LoadError));
		this.RaisePropertyChanged(nameof(ImportText));
		UpdateSummary();
	}

	private void UpdateSummary()
	{
		string total = _rooms.Count.ToString(CultureInfo.CurrentCulture);
		SummaryText = State switch
		{
			FollowedRoomLoadState.Loading => AppLanguage.Current.LoadingFollowedRooms.ToString(total),
			FollowedRoomLoadState.Loaded when HasRooms => AppLanguage.Current.FollowedRoomsSummary.ToString(total, _rooms.Count(static room => room.LiveStatus is LiveStatus.Live).ToString(CultureInfo.CurrentCulture)),
			FollowedRoomLoadState.Loaded or FollowedRoomLoadState.LoginRequired or FollowedRoomLoadState.Failed => null
		};
	}

	private void UpdateSelection()
	{
		if (!_isUpdatingSelection)
		{
			SelectedCount = _rooms.Count(static room => room.IsSelected);
			UpdateVisibleSelection();
		}
	}

	private void UpdateVisibleSelection()
	{
		VisibleSelection =
		(
			SelectedCount > 0 && VisibleRooms.Any(static room => room.IsSelected),
			VisibleRooms.Any(static room => !room.IsAdded && !room.IsSelected)
		);
	}

	// 部分直播间导入失败时，逐个列出名字和原因
	private sealed record ImportFailures(IReadOnlyList<(string RoomName, RoomLookupFailure Failure)> Rooms) : ILocalizedFailure
	{
		public string DisplayText => string.Join(Environment.NewLine, Rooms
			.Select(static room => AppLanguage.Current.NamedReason.ToString(room.RoomName, room.Failure.DisplayText))
			.Prepend(AppLanguage.Current.RoomsImportFailed.ToString(Rooms.Count.ToString(AppLanguage.FormatCulture))));
	}
}
