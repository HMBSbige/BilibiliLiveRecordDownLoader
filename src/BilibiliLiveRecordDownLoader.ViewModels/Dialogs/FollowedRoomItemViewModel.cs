namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public sealed partial class FollowedRoomItemViewModel : ReactiveObject
{
	private readonly Action _onSelectionChanged;
	private readonly string _roomIdText;
	private readonly string _userName;

	public FollowedRoomItemViewModel(FollowedRoomDto room, Action onSelectionChanged)
	{
		_onSelectionChanged = onSelectionChanged;
		RoomId = room.RoomId;
		_userName = room.UserName;
		LiveStatus = room.LiveStatus;
		IsAdded = room.IsAdded;

		_roomIdText = RoomId.ToString(CultureInfo.InvariantCulture);
		DisplayName = _userName.Length > 0 ? _userName : _roomIdText;
		Subtitle = room.Title.Length > 0 ? $"{_roomIdText} · {room.Title}" : _roomIdText;
	}

	public long RoomId { get; }

	public LiveStatus LiveStatus { get; }

	public string DisplayName { get; }

	public string Subtitle { get; }

	[Reactive]
	public partial bool IsAdded { get; private set; }

	public bool IsSelected
	{
		get;
		set
		{
			value &= !IsAdded;

			if (field == value)
			{
				return;
			}

			this.RaiseAndSetIfChanged(ref field, value);
			_onSelectionChanged();
		}
	}

	internal void MarkAdded()
	{
		IsAdded = true;
		IsSelected = false;
	}

	internal bool Matches(string? searchText)
	{
		ReadOnlySpan<char> keyword = searchText.AsSpan().Trim();
		return keyword.IsEmpty || _roomIdText.AsSpan().Contains(keyword, StringComparison.Ordinal) || _userName.AsSpan().Contains(keyword, StringComparison.CurrentCultureIgnoreCase);
	}
}
