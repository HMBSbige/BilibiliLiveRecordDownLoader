namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public closed record StreamCandidate(StreamProtocol Protocol, StreamFormat Format, StreamCodec Codec, long Qn, IReadOnlyList<Uri> Urls)
{
	/// <summary>地址路径里的流名，各个主机相同；路径不是哔哩哔哩的已知形式时为 null</summary>
	public string? StreamName { get; init; }

	/// <summary><paramref name="other"/> 是不是哔哩哔哩从这路流转码出来的：转码的流名是源流名加上 "_" 和后缀</summary>
	public bool IsSourceOf(StreamCandidate other)
	{
		return StreamName is { } name && other.StreamName is { } transcode && transcode.StartsWith(name, StringComparison.Ordinal) && transcode.AsSpan(name.Length) is ['_', _, ..];
	}

	/// <summary><paramref name="AcceptQualities"/> 是接口为这种编码提供的画质，同一房间的不同编码之间可能不同</summary>
	public sealed record Listed(StreamProtocol Protocol, StreamFormat Format, StreamCodec Codec, long Qn, IReadOnlyList<long> AcceptQualities, IReadOnlyList<Uri> Urls) : StreamCandidate(Protocol, Format, Codec, Qn, Urls);

	/// <summary><paramref name="QualityName"/> 是主播放列表给这个画质起的名称</summary>
	/// <remarks>主播放列表列出全部画质，包括 getRoomPlayInfo 不给请求者的一些画质</remarks>
	public sealed record Variant(StreamCodec Codec, long Qn, string? QualityName, IReadOnlyList<Uri> Urls) : StreamCandidate(StreamProtocol.HttpHls, StreamFormat.Fmp4, Codec, Qn, Urls);
}
