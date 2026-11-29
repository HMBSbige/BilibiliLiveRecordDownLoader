namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>第一次拿到标题时 <paramref name="Previous"/> 为 null</summary>
public readonly record struct TitleChange(string? Previous, string Current)
{
	// 第一次拿到标题不算改标题
	public bool IsInitial => Previous is null;
}
