namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

// 出错时提到的是哪一路流
public closed record StreamCandidateDto(StreamFormat Format, StreamCodec Codec)
{
	// getRoomPlayInfo 列出的流
	public sealed record Listed(StreamFormat Format, StreamCodec Codec) : StreamCandidateDto(Format, Codec);

	// 主播放列表里的流；QualityName 是这个直播间给这一档画质起的名称
	public sealed record Variant(StreamFormat Format, StreamCodec Codec, StreamQuality Quality, string? QualityName) : StreamCandidateDto(Format, Codec);
}
