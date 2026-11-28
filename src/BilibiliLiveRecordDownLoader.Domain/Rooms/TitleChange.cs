namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <param name="Previous">第一次拿到标题时为 null</param>
public readonly record struct TitleChange(string? Previous, string Current)
{
	// 第一次拿到标题不算改标题
	public bool IsInitial => Previous is null;
}
