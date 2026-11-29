namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class DanmakuProfileTest
{
	[Test]
	public async Task RoomOffsetOverridesTheGlobalOneAsync()
	{
		AppConfig app = AppConfig.CreateDefault() with { DanmakuOffset = TimeSpan.FromSeconds(2) };

		DanmakuProfile inherited = DanmakuProfile.Create(app, new RoomConfig { RoomId = 1 });
		DanmakuProfile overridden = DanmakuProfile.Create(app, new RoomConfig { RoomId = 1, DanmakuOffset = TimeSpan.FromSeconds(-1) });

		using (Assert.Multiple())
		{
			await Assert.That(inherited.Offset).IsEqualTo(TimeSpan.FromSeconds(2));
			await Assert.That(overridden.Offset).IsEqualTo(TimeSpan.FromSeconds(-1));
		}
	}
}
