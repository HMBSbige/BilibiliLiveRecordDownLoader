namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>第一次拿到标题时 <paramref name="Previous"/> 为 null</summary>
public readonly record struct TitleChange(string? Previous, string Current)
{
	public bool IsInitial => Previous is null;
}
