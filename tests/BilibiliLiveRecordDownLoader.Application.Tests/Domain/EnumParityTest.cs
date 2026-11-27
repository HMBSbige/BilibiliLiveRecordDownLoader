using Bili = BilibiliLive.Enums;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

// 配置里的枚举可以写成名字或数字，旧版配置原样拷贝数字，弹幕文件按数值写大航海等级，所以自有枚举的名字和数值都要与哔哩哔哩库的一致
public sealed class EnumParityTest
{
	private static string[] Members(Type type)
	{
		return [.. Enum.GetNames(type).Zip(Enum.GetValuesAsUnderlyingType(type).Cast<object>(), static (name, value) => $"{name}={value}")];
	}

	[Test]
	[Arguments(typeof(StreamFormat), typeof(Bili.StreamFormat))]
	[Arguments(typeof(StreamCodec), typeof(Bili.StreamCodec))]
	[Arguments(typeof(StreamHostSelection), typeof(Bili.StreamHostSelection))]
	[Arguments(typeof(LiveStatus), typeof(Bili.LiveStatus))]
	[Arguments(typeof(StreamProtocol), typeof(Bili.StreamProtocol))]
	[Arguments(typeof(StreamEndReason), typeof(Bili.StreamEndReason))]
	[Arguments(typeof(GuardLevel), typeof(BilibiliLive.Danmu.GuardLevel))]
	public async Task MembersMatchTheBilibiliEnumAsync(Type own, Type bilibili)
	{
		await Assert.That(Members(own)).IsEquivalentTo(Members(bilibili), CollectionOrdering.Matching);
	}
}
