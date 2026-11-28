using BilibiliLiveRecordDownLoader.Application.Danmaku;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Danmaku;

// 只比较路径，不建文件
public sealed class DanmakuOpenFilesTest
{
	private static readonly string Root = Path.Combine(Path.GetTempPath(), "BilibiliLiveRecordDownLoader.Tests", nameof(DanmakuOpenFilesTest));

	[Test]
	public async Task PathsAreComparedInFullIgnoringCaseAsync()
	{
		DanmakuOpenFiles files = new();
		files.TryAdd(Path.Combine(Root, "Room", "sub", "..", "A.xml"));
		files.TryAdd(Path.Combine(Root, "Room", "B.xml"));
		files.Remove(Path.Combine(Root, "room", ".", "b.XML"));

		using (Assert.Multiple())
		{
			await Assert.That(files.Contains(Path.Combine(Root, "room", "a.XML"))).IsTrue();
			await Assert.That(files.Contains(Path.Combine(Root, "Room", ".", "A.xml"))).IsTrue();
			await Assert.That(files.Contains(Path.Combine(Root, "Room", "B.xml"))).IsFalse();
			await Assert.That(files.Contains(Path.Combine(Root, "Room", "C.xml"))).IsFalse();
		}
	}

	[Test]
	public async Task RegisteringAFileAgainReportsThatItIsAlreadyRegisteredAsync()
	{
		DanmakuOpenFiles files = new();
		bool first = files.TryAdd(Path.Combine(Root, "a.xml"));
		bool again = files.TryAdd(Path.Combine(Root, "A.XML"));
		files.Remove(Path.Combine(Root, "a.xml"));
		bool afterRemoval = files.TryAdd(Path.Combine(Root, "a.xml"));

		await Assert.That((first, again, afterRemoval)).IsEqualTo((true, false, true));
	}
}
